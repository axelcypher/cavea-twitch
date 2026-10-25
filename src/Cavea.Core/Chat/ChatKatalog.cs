using Cavea.Core.Emotes;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Chat;

/// <summary>Badges und Emotes eines Kanals, wie die Nachrichtenzerlegung sie braucht.</summary>
/// <param name="Twitch">Twitch-Emotes, die der angemeldete Nutzer in diesem Kanal benutzen darf.</param>
/// <param name="Drittanbieter">7TV, BTTV und FFZ: erst die des Kanals, dann die globalen.</param>
internal sealed record KatalogStand(BadgeTabelle KanalBadges, BadgeTabelle GlobaleBadges, EmoteTabelle Twitch, EmoteTabelle Drittanbieter);

/// <summary>
/// Badges und Emotes für den Chat. Globale lädt der Katalog einmal und frischt sie alle 30 Minuten auf, zusammen mit
/// den Daten der aufgenommenen Kanäle (Kanal-Badges, eigene Twitch-Emotes, Kanal-Emotes aller Anbieter).
/// </summary>
/// <remarks>
/// Ein Ausfall einzelner Quellen lässt den bisherigen Stand stehen. Ohne Twitch-Anmeldung fragt der Katalog Helix nicht
/// (Badges, eigene Emotes) und lädt nur die Drittanbieter; was dabei ausgelassen wurde, holt
/// <see cref="AusgelassenesNachladenAsync"/> nach der Anmeldung nach. Threadsicher; Leser bekommen unveränderliche Tabellen.
/// </remarks>
internal sealed class ChatKatalog : IAsyncDisposable
{
    internal static readonly TimeSpan Auffrischintervall = TimeSpan.FromMinutes(30);
    internal static readonly TimeSpan WiederholungNachFehler = TimeSpan.FromMinutes(1);

    /// <summary>Vorrang der Drittanbieter bei gleichen Emote-Namen.</summary>
    private static readonly EmoteQuelle[] Drittanbieter = [EmoteQuelle.SiebenTv, EmoteQuelle.Bttv, EmoteQuelle.Ffz];

    private readonly ITwitchAnmeldung _anmeldung;
    private readonly IHelixClient _helix;
    private readonly IReadOnlyList<IEmoteAnbieter> _anbieter;
    private readonly TimeProvider _zeit;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _lebensdauer = new();
    private readonly TaskCompletionSource _globaleGeladen = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _sperre = new();
    private readonly Dictionary<string, KanalEintrag> _kanaele = new(StringComparer.Ordinal);

    private BadgeTabelle _globaleBadges = BadgeTabelle.Leer;
    private Dictionary<EmoteQuelle, IReadOnlyList<Emote>> _globaleEmotes = [];
    private EmoteTabelle? _globaleDrittanbieter;
    private Task _auffrischung = Task.CompletedTask;
    private bool _gestartet;
    private bool _verworfen;

    /// <summary>Ob Helix-Daten mangels Anmeldung ausgelassen wurden; nur unter <see cref="_sperre"/>.</summary>
    private bool _helixAusgelassen;

    public ChatKatalog(ITwitchAnmeldung anmeldung, IHelixClient helix, IEnumerable<IEmoteAnbieter> anbieter, TimeProvider zeit, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(anbieter);
        _anmeldung = anmeldung;
        _helix = helix;
        _anbieter = [.. anbieter.OrderBy(a => a.Quelle)];
        _zeit = zeit;
        _logger = logger;
    }

    /// <summary>Lädt die globalen Daten und startet das Auffrischen; weitere Aufrufe tun nichts.</summary>
    public void Starten()
    {
        lock (_sperre)
        {
            if (_gestartet || _verworfen)
                return;
            _gestartet = true;
            var ct = _lebensdauer.Token;
            _auffrischung = Task.Run(() => AuffrischSchleifeAsync(ct), CancellationToken.None);
        }
    }

    /// <summary>
    /// Nimmt den Kanal auf und wartet, bis seine Daten und die globalen Daten geladen sind (auch wenn Quellen ausfallen).
    /// Ist der Kanal schon aufgenommen, wird nur auf das laufende Laden gewartet.
    /// </summary>
    public Task KanalAufnehmenAsync(string kanalId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kanalId);
        Starten();

        KanalEintrag eintrag;
        lock (_sperre)
        {
            ObjectDisposedException.ThrowIf(_verworfen, this);
            if (!_kanaele.TryGetValue(kanalId, out eintrag!))
            {
                eintrag = new KanalEintrag();
                _kanaele[kanalId] = eintrag;
                var neu = eintrag;
                var lebensdauer = _lebensdauer.Token;
                eintrag.Geladen = Task.Run(() => KanalLadenAsync(kanalId, neu, lebensdauer), CancellationToken.None);
            }
        }

        return Task.WhenAll(eintrag.Geladen, _globaleGeladen.Task).WaitAsync(ct);
    }

    /// <summary>Vergisst den Kanal; seine Daten werden nicht mehr aufgefrischt.</summary>
    public void KanalEntfernen(string kanalId)
    {
        ArgumentNullException.ThrowIfNull(kanalId);
        lock (_sperre)
            _kanaele.Remove(kanalId);
    }

    /// <summary>Der aktuelle Stand für die Zerlegung; für unbekannte Kanäle nur die globalen Daten.</summary>
    public KatalogStand Stand(string kanalId)
    {
        ArgumentNullException.ThrowIfNull(kanalId);
        lock (_sperre)
        {
            if (!_kanaele.TryGetValue(kanalId, out var eintrag))
                return new KatalogStand(BadgeTabelle.Leer, _globaleBadges, EmoteTabelle.Leer, GlobaleDrittanbieterGesperrt());
            return new KatalogStand(eintrag.Badges, _globaleBadges, eintrag.NutzerEmotes, DrittanbieterGesperrt(eintrag));
        }
    }

    /// <summary>Alle im Kanal nutzbaren Emotes ohne doppelte Namen: Twitch vor Kanal- vor globalen Drittanbieter-Emotes.</summary>
    public IReadOnlyCollection<Emote> EmotesFuer(string kanalId)
    {
        var stand = Stand(kanalId);
        var namen = new HashSet<string>(StringComparer.Ordinal);
        return stand.Twitch.Alle.Concat(stand.Drittanbieter.Alle).Where(emote => namen.Add(emote.Name)).ToList();
    }

    /// <summary>Lädt die Daten aller aufgenommenen Kanäle neu, etwa nach einem Nutzerwechsel.</summary>
    public async Task AlleKanaeleNeuLadenAsync(CancellationToken ct)
    {
        List<KeyValuePair<string, KanalEintrag>> kanaele;
        lock (_sperre)
            kanaele = [.. _kanaele];
        foreach (var (kanalId, eintrag) in kanaele)
            await KanalLadenAsync(kanalId, eintrag, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Lädt nach einer Anmeldung sofort nach, was ohne Anmeldung ausgelassen wurde: globale und Kanal-Badges sowie die
    /// eigenen Twitch-Emotes aller aufgenommenen Kanäle. Wurde nichts ausgelassen, tut der Aufruf nichts.
    /// </summary>
    public async Task AusgelassenesNachladenAsync(CancellationToken ct)
    {
        lock (_sperre)
        {
            if (!_helixAusgelassen || _verworfen)
                return;
            _helixAusgelassen = false;
        }

        await GlobaleLadenAsync(ct).ConfigureAwait(false);
        await AlleKanaeleNeuLadenAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        Task[] ladevorgaenge;
        lock (_sperre)
        {
            if (_verworfen)
                return;
            _verworfen = true;
            ladevorgaenge = [_auffrischung, .. _kanaele.Values.Select(k => k.Geladen)];
        }

        await _lebensdauer.CancelAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(ladevorgaenge).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Erwartet beim Beenden.
        }

        _globaleGeladen.TrySetResult();
        _lebensdauer.Dispose();
    }

    private async Task AuffrischSchleifeAsync(CancellationToken ct)
    {
        try
        {
            var kanaeleFaellig = false;
            while (true)
            {
                var erfolgreich = await GlobaleLadenAsync(ct).ConfigureAwait(false);
                _globaleGeladen.TrySetResult();
                if (kanaeleFaellig)
                    await AlleKanaeleNeuLadenAsync(ct).ConfigureAwait(false);

                // Die Kanäle laden bei der Aufnahme selbst; aufgefrischt werden sie im 30-Minuten-Takt.
                kanaeleFaellig = erfolgreich;
                await Task.Delay(erfolgreich ? Auffrischintervall : WiederholungNachFehler, _zeit, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Katalog wird beendet.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Das Auffrischen von Badges und Emotes ist ausgefallen.");
        }
        finally
        {
            _globaleGeladen.TrySetResult();
        }
    }

    /// <returns>
    /// false nur, wenn die globalen Badges trotz Anmeldung scheiterten; dann lohnt eine baldige Wiederholung. Ohne
    /// Anmeldung gibt es nichts zu wiederholen (Emote-Anbieter scheitern still mit leerer Liste).
    /// </returns>
    private async Task<bool> GlobaleLadenAsync(CancellationToken ct)
    {
        var mitHelix = HelixMoeglich();
        var badgesAufgabe = mitHelix ? SicherAsync(() => _helix.GlobaleBadgesAsync(ct), "Globale Badges", ct) : Task.FromResult<IReadOnlyList<BadgeSatz>?>(null);
        var emoteAufgaben = _anbieter.Select(a => (a.Quelle, Aufgabe: SicherAsync(() => a.GlobaleAsync(ct), $"Globale {a.Quelle}-Emotes", ct))).ToList();
        var badges = await badgesAufgabe.ConfigureAwait(false);
        var emotes = new Dictionary<EmoteQuelle, IReadOnlyList<Emote>?>();
        foreach (var (quelle, aufgabe) in emoteAufgaben)
            emotes[quelle] = await aufgabe.ConfigureAwait(false);

        lock (_sperre)
        {
            if (badges is not null)
                _globaleBadges = new BadgeTabelle(badges);
            _globaleEmotes = Zusammenfuehren(_globaleEmotes, emotes);
            _globaleDrittanbieter = null;
            foreach (var eintrag in _kanaele.Values)
                eintrag.Drittanbieter = null;
        }

        return badges is not null || !mitHelix;
    }

    /// <summary>Lädt Kanal-Badges, die Twitch-Emotes des Nutzers und die Kanal-Emotes aller Anbieter parallel.</summary>
    private async Task KanalLadenAsync(string kanalId, KanalEintrag eintrag, CancellationToken ct)
    {
        var mitHelix = HelixMoeglich();
        var badgesAufgabe = mitHelix
            ? SicherAsync(() => _helix.KanalBadgesAsync(kanalId, ct), $"Badges von Kanal {kanalId}", ct)
            : Task.FromResult<IReadOnlyList<BadgeSatz>?>(null);
        var nutzerEmotesAufgabe = mitHelix
            ? SicherAsync(() => _helix.NutzerEmotesAsync(kanalId, ct), "Eigene Twitch-Emotes", ct)
            : Task.FromResult<IReadOnlyList<Emote>?>(null);
        var emoteAufgaben = _anbieter
            .Select(a => (a.Quelle, Aufgabe: SicherAsync(() => a.KanalAsync(kanalId, ct), $"{a.Quelle}-Emotes von Kanal {kanalId}", ct)))
            .ToList();

        var badges = await badgesAufgabe.ConfigureAwait(false);
        var nutzerEmotes = await nutzerEmotesAufgabe.ConfigureAwait(false);
        var emotes = new Dictionary<EmoteQuelle, IReadOnlyList<Emote>?>();
        foreach (var (quelle, aufgabe) in emoteAufgaben)
            emotes[quelle] = await aufgabe.ConfigureAwait(false);

        lock (_sperre)
        {
            if (badges is not null)
                eintrag.Badges = new BadgeTabelle(badges);
            if (nutzerEmotes is not null)
                eintrag.NutzerEmotes = new EmoteTabelle(nutzerEmotes);
            eintrag.Emotes = Zusammenfuehren(eintrag.Emotes, emotes);
            eintrag.Drittanbieter = null;
        }
    }

    /// <summary>
    /// Übernimmt neue Emote-Listen. Eine leere Liste ersetzt eine bisher volle nicht: Anbieter melden Ausfälle
    /// als leere Liste, und ein kurzer Ausfall soll bekannte Emotes nicht verschwinden lassen.
    /// </summary>
    private static Dictionary<EmoteQuelle, IReadOnlyList<Emote>> Zusammenfuehren(
        Dictionary<EmoteQuelle, IReadOnlyList<Emote>> bisher, Dictionary<EmoteQuelle, IReadOnlyList<Emote>?> neu)
    {
        var ergebnis = new Dictionary<EmoteQuelle, IReadOnlyList<Emote>>(bisher);
        foreach (var (quelle, liste) in neu)
        {
            if (liste is { Count: > 0 } || !ergebnis.ContainsKey(quelle))
                ergebnis[quelle] = liste ?? [];
        }

        return ergebnis;
    }

    private EmoteTabelle DrittanbieterGesperrt(KanalEintrag eintrag) =>
        eintrag.Drittanbieter ??= new EmoteTabelle(
            Drittanbieter.SelectMany(quelle => eintrag.Emotes.GetValueOrDefault(quelle) ?? []).Concat(GlobaleDrittanbieterGesperrt().Alle));

    private EmoteTabelle GlobaleDrittanbieterGesperrt() =>
        _globaleDrittanbieter ??= new EmoteTabelle(Drittanbieter.SelectMany(quelle => _globaleEmotes.GetValueOrDefault(quelle) ?? []));

    /// <summary>Helix braucht eine Anmeldung; ohne sie merkt sich der Katalog, dass er später nachladen muss.</summary>
    private bool HelixMoeglich()
    {
        if (_anmeldung.Zustand == AnmeldeZustand.Angemeldet)
            return true;
        lock (_sperre)
            _helixAusgelassen = true;
        return false;
    }

    /// <returns>Das Ergebnis oder null, wenn das Laden scheiterte (protokolliert).</returns>
    private async Task<T?> SicherAsync<T>(Func<Task<T>> laden, string was, CancellationToken ct)
        where T : class
    {
        try
        {
            return await laden().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TwitchAnmeldeFehler ex)
        {
            // Anmeldung gerade abgelaufen oder abgemeldet: kein Fehler des Katalogs, nachgeladen wird nach der Anmeldung.
            _logger.LogDebug(ex, "{Was} brauchen eine Twitch-Anmeldung.", was);
            lock (_sperre)
                _helixAusgelassen = true;
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "{Was} konnten nicht geladen werden.", was);
            return null;
        }
    }

    /// <summary>Daten eines aufgenommenen Kanals; Zugriff nur unter <see cref="_sperre"/>.</summary>
    private sealed class KanalEintrag
    {
        public Task Geladen { get; set; } = Task.CompletedTask;

        public BadgeTabelle Badges { get; set; } = BadgeTabelle.Leer;

        public EmoteTabelle NutzerEmotes { get; set; } = EmoteTabelle.Leer;

        public Dictionary<EmoteQuelle, IReadOnlyList<Emote>> Emotes { get; set; } = [];

        /// <summary>Kanal- vor globalen Drittanbieter-Emotes; null heißt neu aufbauen.</summary>
        public EmoteTabelle? Drittanbieter { get; set; }
    }
}
