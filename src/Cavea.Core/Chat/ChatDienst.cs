using Cavea.Core.Gemeinsam;
using Cavea.Core.Chat.Irc;
using Cavea.Core.Einstellungen;
using Cavea.Core.Emotes;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Chat;

/// <summary>
/// Chat aller geöffneten Kanäle über eine gemeinsame IRC-Verbindung, mit Referenzzählung der Beitritte,
/// Badges und Emotes aller Anbieter sowie dem Nachbau eigener Nachrichten.
/// </summary>
/// <remarks>
/// Globale Badges und Emotes lädt der Dienst einmal und frischt sie alle 30 Minuten auf, zusammen mit denen der
/// beigetretenen Kanäle. Ereignisse kommen auf dem Lesethread der Verbindung.
/// </remarks>
internal sealed class ChatDienst : IChatDienst
{
    /// <summary>Höchstlänge einer Chatnachricht bei Twitch, in Unicode-Codepoints.</summary>
    internal const int HoechsteNachrichtenlaenge = 500;

    internal static readonly TimeSpan Auffrischintervall = TimeSpan.FromMinutes(30);
    internal static readonly TimeSpan WiederholungNachFehler = TimeSpan.FromMinutes(1);

    /// <summary>So lange wartet eine gesendete Nachricht auf ihr USERSTATE, danach gilt sie als verworfen.</summary>
    internal static readonly TimeSpan EigeneNachrichtFrist = TimeSpan.FromSeconds(10);

    /// <summary>So viele Nachrichten je Kanal merkt sich der Dienst, um eigene Antworten mit Bezug zu zeigen.</summary>
    private const int GemerkteNachrichtenJeKanal = 300;

    private static readonly EmoteQuelle[] Drittanbieter = [EmoteQuelle.SiebenTv, EmoteQuelle.Bttv, EmoteQuelle.Ffz];

    private readonly ITwitchAnmeldung _anmeldung;
    private readonly IHelixClient _helix;
    private readonly IReadOnlyList<IEmoteAnbieter> _anbieter;
    private readonly IEinstellungen _einstellungen;
    private readonly TimeProvider _zeit;
    private readonly ILogger<ChatDienst> _logger;
    private readonly IrcVerbindung _irc;
    private readonly CancellationTokenSource _lebensdauer = new();
    private readonly Lock _sperre = new();
    private readonly Dictionary<string, KanalDaten> _nachId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KanalDaten> _nachLogin = new(StringComparer.Ordinal);
    private readonly TaskCompletionSource _globaleGeladen = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private BadgeTabelle _globaleBadges = BadgeTabelle.Leer;
    private Dictionary<EmoteQuelle, IReadOnlyList<Emote>> _globaleEmotes = [];
    private Task _auffrischung = Task.CompletedTask;
    private Task _anmeldewechsel = Task.CompletedTask;
    private bool _auffrischungGestartet;
    private string? _verbundenAls;
    private HervorhebungsStand? _hervorhebung;
    private bool _verworfen;

    public ChatDienst(
        ITwitchAnmeldung anmeldung,
        IHelixClient helix,
        IEnumerable<IEmoteAnbieter> anbieter,
        IEinstellungen einstellungen,
        IWebSocketFabrik fabrik,
        TimeProvider zeit,
        ILogger<ChatDienst> logger)
    {
        _anmeldung = anmeldung;
        _helix = helix;
        _anbieter = [.. anbieter.OrderBy(a => a.Quelle)];
        _einstellungen = einstellungen;
        _zeit = zeit;
        _logger = logger;

        _irc = new IrcVerbindung(anmeldung, fabrik, zeit, logger);
        _irc.ZustandGeaendert += (_, _) => Ereignisse.Ausloesen(ZustandGeaendert, this, _logger);
        _irc.NachrichtEmpfangen += IrcNachrichtEmpfangen;
        _irc.AnmeldungGescheitert += AnmeldungGescheitert;
        _anmeldung.ZugangGeaendert += ZugangGeaendert;
    }

    public VerbindungsZustand Zustand => _irc.Zustand;

    public event EventHandler? ZustandGeaendert;

    public event EventHandler<ChatEreignis>? EreignisEmpfangen;

    /// <exception cref="TwitchAnmeldeFehler">Ohne Anmeldung oder wenn Twitch die Chat-Anmeldung ablehnt.</exception>
    public async Task VerbindenAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_verworfen, this);
        var zugang = _anmeldung.Zugang;
        if (zugang is null || _anmeldung.Zustand != AnmeldeZustand.Angemeldet)
            throw new TwitchAnmeldeFehler("Für den Chat ist eine Twitch-Anmeldung nötig.");

        lock (_sperre)
            _verbundenAls = zugang.NutzerId;
        AuffrischungStarten();
        await _irc.StartenAsync(ct);
    }

    public async Task BeitretenAsync(Kanal kanal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(kanal);
        ArgumentException.ThrowIfNullOrWhiteSpace(kanal.Id);
        var login = kanal.Login.ToLowerInvariant();
        IrcVerbindung.LoginPruefen(login);

        KanalDaten daten;
        lock (_sperre)
        {
            ObjectDisposedException.ThrowIf(_verworfen, this);
            if (!_nachId.TryGetValue(kanal.Id, out daten!))
            {
                daten = new KanalDaten(kanal with { Login = login });
                _nachId[kanal.Id] = daten;
                _nachLogin[login] = daten;
                var neu = daten;
                var lebensdauer = _lebensdauer.Token;
                daten.Geladen = Task.Run(() => KanalLadenAsync(neu, lebensdauer));
            }

            daten.Beitritte++;
        }

        AuffrischungStarten();
        await _irc.BeitretenAsync(login, ct);
        await Task.WhenAll(daten.Geladen, _globaleGeladen.Task).WaitAsync(ct);
    }

    public async Task VerlassenAsync(string kanalId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(kanalId);
        string login;
        lock (_sperre)
        {
            if (!_nachId.TryGetValue(kanalId, out var daten))
                return;
            if (--daten.Beitritte > 0)
                return;

            _nachId.Remove(kanalId);
            _nachLogin.Remove(daten.Kanal.Login);
            login = daten.Kanal.Login;
        }

        await _irc.VerlassenAsync(login, ct);
    }

    /// <exception cref="TwitchFehler">Ohne Verbindung, ohne Beitritt oder bei zu langer Nachricht.</exception>
    public async Task SendenAsync(string kanalId, string text, string? antwortAufNachrichtId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(kanalId);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (_anmeldung.Zugang is null)
            throw new TwitchAnmeldeFehler("Zum Schreiben ist eine Twitch-Anmeldung nötig.");
        if (Zustand != VerbindungsZustand.Verbunden)
            throw new TwitchFehler("Nicht mit dem Twitch-Chat verbunden.");

        var bereinigt = text.ReplaceLineEndings(" ");
        var laenge = NachrichtenZerleger.Codepoints(bereinigt);
        if (laenge > HoechsteNachrichtenlaenge)
            throw new TwitchFehler($"Die Nachricht ist zu lang ({laenge} von höchstens {HoechsteNachrichtenlaenge} Zeichen).");

        var ausstehend = new AusstehendeNachricht(bereinigt, antwortAufNachrichtId);
        KanalDaten daten;
        lock (_sperre)
        {
            if (!_nachId.TryGetValue(kanalId, out daten!))
                throw new TwitchFehler("Diesem Chat ist die App nicht beigetreten.");

            // Vor dem Senden einreihen: Das USERSTATE kann eintreffen, bevor das Senden zurückkehrt.
            daten.Ausstehend.Enqueue(ausstehend);
        }

        try
        {
            await _irc.NachrichtSendenAsync(daten.Kanal.Login, bereinigt, antwortAufNachrichtId, ct);
            lock (_sperre)
                ausstehend.GesendetUm = _zeit.GetUtcNow();
        }
        catch
        {
            lock (_sperre)
            {
                var uebrige = daten.Ausstehend.Where(a => !ReferenceEquals(a, ausstehend)).ToList();
                daten.Ausstehend.Clear();
                foreach (var eintrag in uebrige)
                    daten.Ausstehend.Enqueue(eintrag);
            }

            throw;
        }
    }

    public IReadOnlyCollection<Emote> EmotesFuer(string kanalId)
    {
        ArgumentNullException.ThrowIfNull(kanalId);
        lock (_sperre)
        {
            if (!_nachId.TryGetValue(kanalId, out var daten))
                return OhneDoppelteNamen(GlobaleDrittanbieterGesperrt());

            // Twitch-Emotes vor denen der Anbieter, wie bei der Zerlegung eigener Nachrichten.
            return OhneDoppelteNamen(daten.NutzerEmotes.Alle.Concat(DrittanbieterTabelleGesperrt(daten).Alle));
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task[] ladevorgaenge;
        Task anmeldewechsel;
        lock (_sperre)
        {
            if (_verworfen)
                return;
            _verworfen = true;
            ladevorgaenge = [_auffrischung, .. _nachId.Values.Select(k => k.Geladen)];
            anmeldewechsel = _anmeldewechsel;
        }

        _anmeldung.ZugangGeaendert -= ZugangGeaendert;
        await _lebensdauer.CancelAsync();
        await anmeldewechsel;
        await _irc.DisposeAsync();
        try
        {
            await Task.WhenAll(ladevorgaenge);
        }
        catch (OperationCanceledException)
        {
            // Erwartet beim Beenden.
        }

        _globaleGeladen.TrySetResult();
        _lebensdauer.Dispose();
    }

    private void IrcNachrichtEmpfangen(object? sender, IrcNachricht nachricht)
    {
        try
        {
            if (Abbilden(nachricht) is { } ereignis)
                Ereignisse.Ausloesen(EreignisEmpfangen, this, ereignis, _logger);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Chat-Nachricht {Kommando} konnte nicht verarbeitet werden.", nachricht.Kommando);
        }
    }

    private ChatEreignis? Abbilden(IrcNachricht nachricht)
    {
        if (nachricht.Kanal is not { } login)
            return null;

        var jetzt = _zeit.GetUtcNow();
        var ich = _anmeldung.Zugang is { } zugang ? new EigenerNutzer(zugang.NutzerId, zugang.Login, zugang.Anzeigename) : null;
        var hervorhebung = HervorhebungFuer(ich);

        KanalDaten daten;
        ChatKontext kontext;
        lock (_sperre)
        {
            if (!_nachLogin.TryGetValue(login, out daten!))
                return null;
            kontext = new ChatKontext(
                daten.Kanal.Id, daten.Badges, _globaleBadges, daten.NutzerEmotes, DrittanbieterTabelleGesperrt(daten), ich, hervorhebung);
        }

        switch (nachricht.Kommando)
        {
            case "PRIVMSG":
                var chatNachricht = ChatAbbildung.Nachricht(nachricht, kontext, jetzt);
                Merken(daten, chatNachricht);
                return chatNachricht;

            case "USERNOTICE":
                var hinweis = ChatAbbildung.Hinweis(nachricht, kontext, jetzt);
                if (hinweis.Begleitnachricht is { } begleitnachricht)
                    Merken(daten, begleitnachricht);
                return hinweis;

            case "CLEARMSG":
                return ChatAbbildung.Geloescht(nachricht, kontext, jetzt);

            case "CLEARCHAT":
                return ChatAbbildung.Geleert(nachricht, kontext, jetzt);

            case "ROOMSTATE":
                lock (_sperre)
                {
                    daten.Raum = ChatAbbildung.Raum(nachricht, kontext, daten.Raum, jetzt);
                    return daten.Raum;
                }

            case "NOTICE":
                // Abgewiesene Nachrichten (msg_duplicate, msg_ratelimit, msg_slowmode …) bekommen kein USERSTATE.
                if (nachricht.Tag("msg-id")?.StartsWith("msg_", StringComparison.Ordinal) == true)
                {
                    lock (_sperre)
                        daten.Ausstehend.TryDequeue(out _);
                }

                return ChatAbbildung.Meldung(nachricht, kontext, jetzt);

            case "USERSTATE":
                return EigeneNachricht(nachricht, daten, kontext, jetzt);

            default:
                return null;
        }
    }

    /// <summary>USERSTATE mit <c>id</c> bestätigt die älteste ausstehende eigene Nachricht; ohne <c>id</c> kam es vom Beitritt.</summary>
    private ChatNachricht? EigeneNachricht(IrcNachricht userState, KanalDaten daten, ChatKontext kontext, DateTimeOffset jetzt)
    {
        if (userState.TagMitWert("id") is null || kontext.Ich is null)
            return null;

        AusstehendeNachricht? gesendet;
        Antwortbezug? antwort = null;
        lock (_sperre)
        {
            // Nachrichten, die Twitch still verworfen hat, bekommen nie ein USERSTATE. Die Frist läuft erst ab dem
            // Senden, weil die Senderate eine Nachricht vorher bis zu 30 Sekunden zurückhalten kann.
            while (daten.Ausstehend.TryPeek(out var aeltester) && aeltester.GesendetUm is { } gesendetUm && jetzt - gesendetUm > EigeneNachrichtFrist)
                daten.Ausstehend.Dequeue();
            if (!daten.Ausstehend.TryDequeue(out gesendet))
                return null;
            if (gesendet.AntwortAuf is { } elternId)
                antwort = daten.Gemerkt.GetValueOrDefault(elternId);
        }

        var eigene = ChatAbbildung.EigeneNachricht(userState, gesendet.Text, antwort, kontext, jetzt);
        Merken(daten, eigene);
        return eigene;
    }

    private void Merken(KanalDaten daten, ChatNachricht nachricht)
    {
        if (nachricht.Id.Length == 0)
            return;

        lock (_sperre)
        {
            if (!daten.Gemerkt.TryAdd(nachricht.Id, new Antwortbezug(nachricht.Id, nachricht.Absender.Login, nachricht.Absender.Anzeigename, nachricht.Rohtext)))
                return;
            daten.GemerktReihenfolge.Enqueue(nachricht.Id);
            if (daten.GemerktReihenfolge.Count > GemerkteNachrichtenJeKanal)
                daten.Gemerkt.Remove(daten.GemerktReihenfolge.Dequeue());
        }
    }

    private void AnmeldungGescheitert(object? sender, TwitchFehler fehler)
    {
        List<string> kanalIds;
        lock (_sperre)
            kanalIds = [.. _nachId.Keys];

        var jetzt = _zeit.GetUtcNow();
        foreach (var kanalId in kanalIds)
            Ereignisse.Ausloesen(EreignisEmpfangen, this, new Systemmeldung(kanalId, jetzt, fehler.Message), _logger);
    }

    /// <summary>Abmeldung trennt den Chat, ein anderer Nutzer verbindet ihn neu; Token-Erneuerungen ändern nichts.</summary>
    private void ZugangGeaendert(object? sender, EventArgs e)
    {
        var zugang = _anmeldung.Zustand == AnmeldeZustand.Angemeldet ? _anmeldung.Zugang : null;
        lock (_sperre)
        {
            if (_verworfen || _verbundenAls is null || _verbundenAls == zugang?.NutzerId)
                return;
            _verbundenAls = zugang?.NutzerId;

            // Wechsel nacheinander abarbeiten, falls sich die Anmeldung kurz hintereinander mehrfach ändert.
            var neuVerbinden = zugang is not null;
            var ct = _lebensdauer.Token;
            _anmeldewechsel = _anmeldewechsel
                .ContinueWith(_ => NachAnmeldewechselAsync(neuVerbinden, ct), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default)
                .Unwrap();
        }
    }

    /// <remarks>Wirft nie; Fehler landen im Protokoll.</remarks>
    private async Task NachAnmeldewechselAsync(bool neuVerbinden, CancellationToken ct)
    {
        try
        {
            await _irc.StoppenAsync();
            if (!neuVerbinden)
            {
                _logger.LogInformation("Von Twitch abgemeldet; der Chat ist getrennt.");
                return;
            }

            _logger.LogInformation("Anderer Twitch-Nutzer angemeldet; der Chat verbindet sich neu.");
            await _irc.StartenAsync(ct);
            await AlleKanaeleLadenAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Dienst wird beendet.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Der Chat konnte nach dem Anmeldewechsel nicht neu verbunden werden.");
        }
    }

    private void AuffrischungStarten()
    {
        lock (_sperre)
        {
            if (_auffrischungGestartet || _verworfen)
                return;
            _auffrischungGestartet = true;
            var ct = _lebensdauer.Token;
            _auffrischung = Task.Run(() => AuffrischSchleifeAsync(ct));
        }
    }

    private async Task AuffrischSchleifeAsync(CancellationToken ct)
    {
        try
        {
            var kanaeleFaellig = false;
            while (true)
            {
                var erfolgreich = await GlobaleLadenAsync(ct);
                _globaleGeladen.TrySetResult();
                if (kanaeleFaellig)
                    await AlleKanaeleLadenAsync(ct);

                // Die Kanäle laden beim Beitritt selbst; aufgefrischt werden sie im 30-Minuten-Takt.
                kanaeleFaellig = erfolgreich;
                await Task.Delay(erfolgreich ? Auffrischintervall : WiederholungNachFehler, _zeit, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Dienst wird beendet.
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

    /// <returns>true, wenn die globalen Badges geladen wurden (Emote-Anbieter scheitern still mit leerer Liste).</returns>
    private async Task<bool> GlobaleLadenAsync(CancellationToken ct)
    {
        var badgesAufgabe = SicherAsync(() => _helix.GlobaleBadgesAsync(ct), "Globale Badges", ct);
        var emoteAufgaben = _anbieter.Select(a => (a.Quelle, Aufgabe: SicherAsync(() => a.GlobaleAsync(ct), $"Globale {a.Quelle}-Emotes", ct))).ToList();
        var badges = await badgesAufgabe;
        var emotes = new Dictionary<EmoteQuelle, IReadOnlyList<Emote>?>();
        foreach (var (quelle, aufgabe) in emoteAufgaben)
            emotes[quelle] = await aufgabe;

        lock (_sperre)
        {
            if (badges is not null)
                _globaleBadges = new BadgeTabelle(badges);
            _globaleEmotes = Zusammenfuehren(_globaleEmotes, emotes);
            foreach (var daten in _nachId.Values)
                daten.Drittanbieter = null;
        }

        return badges is not null;
    }

    private async Task AlleKanaeleLadenAsync(CancellationToken ct)
    {
        List<KanalDaten> kanaele;
        lock (_sperre)
            kanaele = [.. _nachId.Values];
        foreach (var daten in kanaele)
            await KanalLadenAsync(daten, ct);
    }

    /// <summary>Lädt Kanal-Badges, die Twitch-Emotes des Nutzers und die Kanal-Emotes aller Anbieter parallel.</summary>
    private async Task KanalLadenAsync(KanalDaten daten, CancellationToken ct)
    {
        var kanalId = daten.Kanal.Id;
        var badgesAufgabe = SicherAsync(() => _helix.KanalBadgesAsync(kanalId, ct), $"Badges von {daten.Kanal.Login}", ct);
        var nutzerEmotesAufgabe = SicherAsync(() => _helix.NutzerEmotesAsync(kanalId, ct), "Eigene Twitch-Emotes", ct);
        var emoteAufgaben = _anbieter
            .Select(a => (a.Quelle, Aufgabe: SicherAsync(() => a.KanalAsync(kanalId, ct), $"{a.Quelle}-Emotes von {daten.Kanal.Login}", ct)))
            .ToList();

        var badges = await badgesAufgabe;
        var nutzerEmotes = await nutzerEmotesAufgabe;
        var emotes = new Dictionary<EmoteQuelle, IReadOnlyList<Emote>?>();
        foreach (var (quelle, aufgabe) in emoteAufgaben)
            emotes[quelle] = await aufgabe;

        lock (_sperre)
        {
            if (badges is not null)
                daten.Badges = new BadgeTabelle(badges);
            if (nutzerEmotes is not null)
                daten.NutzerEmotes = new EmoteTabelle(nutzerEmotes);
            daten.Emotes = Zusammenfuehren(daten.Emotes, emotes);
            daten.Drittanbieter = null;
        }
    }

    /// <summary>
    /// Übernimmt neue Emote-Listen. Eine leere Liste ersetzt eine bisher volle nicht: Anbieter melden Ausfälle
    /// als leere Liste, und ein kurzer Ausfall soll bekannte Emotes nicht verschwinden lassen.
    /// </summary>
    private static Dictionary<EmoteQuelle, IReadOnlyList<Emote>> Zusammenfuehren(
        IReadOnlyDictionary<EmoteQuelle, IReadOnlyList<Emote>> bisher, Dictionary<EmoteQuelle, IReadOnlyList<Emote>?> neu)
    {
        var ergebnis = new Dictionary<EmoteQuelle, IReadOnlyList<Emote>>(bisher);
        foreach (var (quelle, liste) in neu)
        {
            if (liste is { Count: > 0 } || !ergebnis.ContainsKey(quelle))
                ergebnis[quelle] = liste ?? [];
        }

        return ergebnis;
    }

    private EmoteTabelle DrittanbieterTabelleGesperrt(KanalDaten daten) =>
        daten.Drittanbieter ??= new EmoteTabelle(
            Drittanbieter.SelectMany(quelle => daten.Emotes.GetValueOrDefault(quelle) ?? []).Concat(GlobaleDrittanbieterGesperrt()));

    private List<Emote> GlobaleDrittanbieterGesperrt() =>
        Drittanbieter.SelectMany(quelle => _globaleEmotes.GetValueOrDefault(quelle) ?? []).ToList();

    private static List<Emote> OhneDoppelteNamen(IEnumerable<Emote> emotes)
    {
        var namen = new HashSet<string>(StringComparer.Ordinal);
        return emotes.Where(emote => namen.Add(emote.Name)).ToList();
    }

    private Hervorhebung HervorhebungFuer(EigenerNutzer? ich)
    {
        var woerter = _einstellungen.Aktuell.Hervorhebungen;
        var stand = Volatile.Read(ref _hervorhebung);
        if (stand is not null && stand.Ich == ich && ReferenceEquals(stand.Woerter, woerter))
            return stand.Hervorhebung;

        var hervorhebung = Hervorhebung.Erstellen([ich?.Login, ich?.Anzeigename, .. woerter]);
        Volatile.Write(ref _hervorhebung, new HervorhebungsStand(ich, woerter, hervorhebung));
        return hervorhebung;
    }

    /// <returns>Das Ergebnis oder null, wenn das Laden scheiterte (protokolliert).</returns>
    private async Task<T?> SicherAsync<T>(Func<Task<T>> laden, string was, CancellationToken ct)
        where T : class
    {
        try
        {
            return await laden();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "{Was} konnten nicht geladen werden.", was);
            return null;
        }
    }

    /// <summary>Gesendete Nachricht, die noch auf ihr USERSTATE wartet; Zugriff nur unter <see cref="_sperre"/>.</summary>
    private sealed class AusstehendeNachricht(string text, string? antwortAuf)
    {
        public string Text { get; } = text;

        public string? AntwortAuf { get; } = antwortAuf;

        /// <summary>Wann die Nachricht wirklich hinausging; null, solange sie noch an der Senderate wartet.</summary>
        public DateTimeOffset? GesendetUm { get; set; }
    }

    private sealed record HervorhebungsStand(EigenerNutzer? Ich, IReadOnlyList<string> Woerter, Hervorhebung Hervorhebung);

    /// <summary>Alles zu einem beigetretenen Kanal; Zugriff nur unter <see cref="_sperre"/>.</summary>
    private sealed class KanalDaten(Kanal kanal)
    {
        public Kanal Kanal { get; } = kanal;

        public int Beitritte { get; set; }

        public Task Geladen { get; set; } = Task.CompletedTask;

        public BadgeTabelle Badges { get; set; } = BadgeTabelle.Leer;

        public EmoteTabelle NutzerEmotes { get; set; } = EmoteTabelle.Leer;

        public IReadOnlyDictionary<EmoteQuelle, IReadOnlyList<Emote>> Emotes { get; set; } = new Dictionary<EmoteQuelle, IReadOnlyList<Emote>>();

        /// <summary>Kanal- vor globalen Drittanbieter-Emotes; null heißt neu aufbauen.</summary>
        public EmoteTabelle? Drittanbieter { get; set; }

        public RaumStatus? Raum { get; set; }

        public Queue<AusstehendeNachricht> Ausstehend { get; } = new();

        public Dictionary<string, Antwortbezug> Gemerkt { get; } = new(StringComparer.Ordinal);

        public Queue<string> GemerktReihenfolge { get; } = new();
    }
}
