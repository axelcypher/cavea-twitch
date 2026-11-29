using Cavea.Core.Ablage;
using Cavea.Core.Einstellungen;
using Cavea.Core.Gemeinsam;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Yamtrack;

/// <summary>
/// Meldet Twitch-Watchtime an Yamtrack: Minutenbuchhaltung (<see cref="ZuschauSitzungen"/>), dauerhafte
/// Warteschlange (<see cref="ScrobbleWarteschlange"/>, atomar gespeichert) und ein einzelner Sendelauf, der bei
/// Fehlern mit wachsendem Abstand wiederholt.
/// </summary>
/// <remarks>
/// <see cref="Abgleichen"/> kommt vom UI-Thread und kehrt sofort zurück; Speichern und Senden laufen auf dem Pool.
/// Fehler erscheinen nur im <see cref="Status"/>, nie als Ausnahme beim Aufrufer.
/// </remarks>
internal sealed class YamtrackScrobbler : IYamtrackScrobbler
{
    /// <summary>Abstand des Takts, der Minuten fortschreibt und fällige Berichte auslöst.</summary>
    internal static readonly TimeSpan Taktabstand = TimeSpan.FromSeconds(30);

    /// <summary>Wartezeit, wenn erst der Nutzer etwas ändern muss (Token, Twitch in Yamtrack aktivieren, Adresse).</summary>
    internal static readonly TimeSpan WartezeitNachKonfigurationsfehler = TimeSpan.FromMinutes(15);

    /// <summary>Wie lange nach einem gescheiterten Helix-Abruf keine Profilbilder nachgeladen werden.</summary>
    internal static readonly TimeSpan BildPause = TimeSpan.FromMinutes(5);

    private readonly IYamtrackClient _client;
    private readonly IYamtrackTokenSpeicher _tokenSpeicher;
    private readonly IEinstellungen _einstellungen;
    private readonly IHelixClient _helix;
    private readonly TimeProvider _zeit;
    private readonly ILogger<YamtrackScrobbler> _logger;
    private readonly AtomareJsonDatei<WarteschlangenDatei> _datei;

    private readonly Lock _sperre = new();
    private readonly ZuschauSitzungen _sitzungen;
    private readonly ScrobbleWarteschlange _schlange = new();
    private readonly Dictionary<string, string?> _profilbilder = new(StringComparer.Ordinal);
    private readonly HashSet<string> _bilderInArbeit = new(StringComparer.Ordinal);
    private readonly Backoff _backoff;
    private readonly SemaphoreSlim _sendeSperre = new(1, 1);
    private readonly SemaphoreSlim _speicherSperre = new(1, 1);
    private readonly CancellationTokenSource _abbruch = new();
    private readonly List<Task> _laufend = [];

    private IReadOnlyList<Abspielstelle> _letzteStellen = [];
    private string? _token;
    private ITimer? _takt;
    private ITimer? _wiederholung;
    private DateTimeOffset? _wartetBis;
    private DateTimeOffset _bildPauseBis = DateTimeOffset.MinValue;
    private bool? _twitchFreigegeben;
    private string? _fehler;
    private int _sendenAngefordert;
    private bool _gestartet;
    private bool _beendet;
    private int _entsorgt;
    private YamtrackStatus _status = new(YamtrackZustand.Aus, "Yamtrack aus", 0);
    private YamtrackStatus? _gemeldet;

    public YamtrackScrobbler(
        IYamtrackClient client,
        IYamtrackTokenSpeicher tokenSpeicher,
        IEinstellungen einstellungen,
        IHelixClient helix,
        CaveaPfade pfade,
        TimeProvider zeit,
        ILogger<YamtrackScrobbler> logger)
        : this(client, tokenSpeicher, einstellungen, helix, pfade, zeit, logger, neueSitzungsId: null, zufall: null)
    {
    }

    internal YamtrackScrobbler(
        IYamtrackClient client,
        IYamtrackTokenSpeicher tokenSpeicher,
        IEinstellungen einstellungen,
        IHelixClient helix,
        CaveaPfade pfade,
        TimeProvider zeit,
        ILogger<YamtrackScrobbler> logger,
        Func<string>? neueSitzungsId,
        Random? zufall)
    {
        ArgumentNullException.ThrowIfNull(pfade);
        _client = client;
        _tokenSpeicher = tokenSpeicher;
        _einstellungen = einstellungen;
        _helix = helix;
        _zeit = zeit;
        _logger = logger;
        _datei = new AtomareJsonDatei<WarteschlangenDatei>(pfade.YamtrackWarteschlangeDatei, WarteschlangenJson.Default.WarteschlangenDatei, logger, zeit);
        _sitzungen = new ZuschauSitzungen(Profilbild, neueSitzungsId);
        _backoff = new Backoff(TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(15), zufall);
    }

    public YamtrackStatus Status
    {
        get
        {
            lock (_sperre)
                return _status;
        }
    }

    public bool HatToken
    {
        get
        {
            lock (_sperre)
                return _token is not null;
        }
    }

    public event EventHandler? StatusGeaendert;

    /// <summary>Für Tests: die aktuell wartenden Berichte.</summary>
    internal IReadOnlyList<ScrobbleBericht> Ausstehend
    {
        get
        {
            lock (_sperre)
                return _schlange.Berichte;
        }
    }

    public async Task StartenAsync(CancellationToken ct)
    {
        string? token = null;
        try
        {
            token = await _tokenSpeicher.LadenAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Das Yamtrack-Token ließ sich nicht laden.");
        }

        WarteschlangenDatei? gespeichert = null;
        try
        {
            gespeichert = await _datei.LesenAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Die Yamtrack-Warteschlange ließ sich nicht laden; sie beginnt leer.");
        }

        lock (_sperre)
        {
            if (_gestartet || _beendet || Volatile.Read(ref _entsorgt) != 0)
                return;
            _gestartet = true;
            _token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
            if (gespeichert is not null)
                _schlange.Laden(gespeichert);
            _takt = _zeit.CreateTimer(_ => TaktOhneAusnahme(), null, Taktabstand, Taktabstand);
        }

        if (gespeichert is { Offen.Count: > 0 } || gespeichert is { Berichte.Count: > 0 })
            _logger.LogInformation("Yamtrack: {Anzahl} gespeicherte Berichte aus dem letzten Lauf.", Ausstehend.Count);

        _einstellungen.Geaendert += BeiEinstellungenGeaendert;
        SpeichernAnstossen();
        AbgleichenIntern(null);
        SendenAnstossen();
    }

    public void Abgleichen(IReadOnlyList<Abspielstelle> stellen)
    {
        ArgumentNullException.ThrowIfNull(stellen);
        AbgleichenIntern(stellen);
    }

    public async Task TokenSpeichernAsync(string? token, CancellationToken ct)
    {
        var neu = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        await _tokenSpeicher.SpeichernAsync(neu, ct).ConfigureAwait(false);
        lock (_sperre)
        {
            _token = neu;
            NeuVersuchenVorbereiten();
        }

        _logger.LogInformation(neu is null ? "Yamtrack-Token gelöscht." : "Yamtrack-Token gespeichert.");
        AbgleichenIntern(null);
        SendenAnstossen();
    }

    public async Task<YamtrackPruefung> VerbindungTestenAsync(string adresse, string? token, CancellationToken ct)
    {
        var basis = YamtrackAdresse.Lesen(adresse);
        if (basis is null)
            return new YamtrackPruefung(false, "Bitte eine gültige Adresse angeben, etwa https://yamtrack.example.org.");

        string? zuPruefen;
        lock (_sperre)
            zuPruefen = string.IsNullOrWhiteSpace(token) ? _token : token.Trim();
        if (zuPruefen is null)
            return new YamtrackPruefung(false, "Bitte ein Yamtrack-Token eingeben.");

        try
        {
            var konto = await _client.KontoAbfragenAsync(basis, zuPruefen, ct).ConfigureAwait(false);
            var nutzer = string.IsNullOrWhiteSpace(konto.Nutzername) ? "unbekannt" : konto.Nutzername;
            return konto.TwitchAktiv
                ? new YamtrackPruefung(true, $"Verbunden als {nutzer}. Twitch-Watchtime ist in Yamtrack aktiviert.")
                : new YamtrackPruefung(false, $"Verbunden als {nutzer}, aber Twitch ist in Yamtrack nicht als Scrobble-Typ aktiviert (oder der Server kennt Twitch noch nicht).");
        }
        catch (YamtrackFehler ex)
        {
            return new YamtrackPruefung(false, ex.Message);
        }
    }

    public async Task BeendenAsync(CancellationToken ct)
    {
        lock (_sperre)
        {
            if (_beendet)
                return;
            _beendet = true;
            _takt?.Dispose();
            _takt = null;
            foreach (var bericht in _sitzungen.AlleBeenden(_zeit.GetUtcNow()))
                _schlange.Einreihen(bericht);
            _schlange.OffenSetzen([]);
            _wartetBis = null;
        }

        try
        {
            await SpeichernAsync(ct).ConfigureAwait(false);
            await AbarbeitenAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Yamtrack: Senden beim Beenden abgebrochen; {Anzahl} Berichte gehen beim nächsten Start raus.", Ausstehend.Count);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _entsorgt, 1) != 0)
            return;

        _einstellungen.Geaendert -= BeiEinstellungenGeaendert;
        Task[] laufend;
        lock (_sperre)
        {
            _takt?.Dispose();
            _takt = null;
            _wiederholung?.Dispose();
            _wiederholung = null;
            laufend = [.. _laufend];
        }

        await _abbruch.CancelAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(laufend).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or YamtrackFehler or IOException)
        {
            // Beim Beenden ohne Belang; die Warteschlange liegt gespeichert vor.
        }

        _abbruch.Dispose();
        _sendeSperre.Dispose();
        _speicherSperre.Dispose();
    }

    /// <summary>Für Tests und den Wiederholungstimer: arbeitet die Warteschlange ab, bis sie leer ist oder ein Fehler auftritt.</summary>
    internal async Task AbarbeitenAsync(CancellationToken ct)
    {
        Interlocked.Exchange(ref _sendenAngefordert, 1);
        while (Volatile.Read(ref _sendenAngefordert) == 1)
        {
            // Läuft schon ein Durchgang, sieht er die Anforderung und arbeitet weiter.
            if (!await _sendeSperre.WaitAsync(0, ct).ConfigureAwait(false))
                return;
            try
            {
                while (Interlocked.Exchange(ref _sendenAngefordert, 0) == 1)
                    await DurchgangAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                _sendeSperre.Release();
            }
        }
    }

    /// <summary>Für Tests: ein Takt ohne Timer.</summary>
    internal void Takt()
    {
        bool geaendert;
        lock (_sperre)
        {
            if (_beendet || !_gestartet)
                return;
            var jetzt = _zeit.GetUtcNow();
            geaendert = false;
            if (Erfasst())
            {
                foreach (var bericht in _sitzungen.Takt(jetzt))
                    geaendert |= _schlange.Einreihen(bericht);
            }

            geaendert |= _schlange.OffenSetzen(_sitzungen.OffeneStaende());
            StatusBerechnen(jetzt);
        }

        StatusMelden();
        if (geaendert)
        {
            SpeichernAnstossen();
            SendenAnstossen();
        }
    }

    // Eine Ausnahme im Timer-Rückruf beendete den Prozess; die Wiedergabe darf daran nie hängen.
    private void TaktOhneAusnahme()
    {
        try
        {
            Takt();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Yamtrack-Takt ist fehlgeschlagen.");
        }
    }

    private void AbgleichenIntern(IReadOnlyList<Abspielstelle>? stellen)
    {
        bool geaendert;
        lock (_sperre)
        {
            if (stellen is not null)
                _letzteStellen = stellen;
            if (_beendet || !_gestartet)
                return;

            var jetzt = _zeit.GetUtcNow();
            geaendert = false;

            // Ausgeschaltet oder nicht eingerichtet: keine Minuten sammeln, laufende Sitzungen enden.
            foreach (var bericht in _sitzungen.Abgleichen(Erfasst() ? _letzteStellen : [], jetzt))
                geaendert |= _schlange.Einreihen(bericht);
            geaendert |= _schlange.OffenSetzen(_sitzungen.OffeneStaende());
            StatusBerechnen(jetzt);
        }

        StatusMelden();
        BilderVorladen();
        if (geaendert)
        {
            SpeichernAnstossen();
            SendenAnstossen();
        }
    }

    /// <summary>Ob gerade Minuten gesammelt werden: eingeschaltet, Adresse gültig, Token vorhanden. Unter der Sperre.</summary>
    private bool Erfasst()
    {
        var e = _einstellungen.Aktuell;
        return e.YamtrackAktiv && _token is not null && YamtrackAdresse.Lesen(e.YamtrackAdresse) is not null;
    }

    private void BeiEinstellungenGeaendert(object? sender, EventArgs e)
    {
        lock (_sperre)
            NeuVersuchenVorbereiten();
        AbgleichenIntern(null);
        SendenAnstossen();
    }

    /// <summary>Nach einer Änderung durch den Nutzer sofort neu versuchen statt die Wartezeit abzusitzen. Unter der Sperre.</summary>
    private void NeuVersuchenVorbereiten()
    {
        _twitchFreigegeben = null;
        _fehler = null;
        _wartetBis = null;
        _backoff.Zuruecksetzen();
    }

    private void SendenAnstossen() => Hintergrund(() => AbarbeitenAsync(_abbruch.Token), "Berichte senden");

    private void SpeichernAnstossen() => Hintergrund(() => SpeichernAsync(_abbruch.Token), "Warteschlange speichern");

    /// <summary>Startet Arbeit auf dem Pool, merkt sie sich für <see cref="DisposeAsync"/> und loggt Fehler.</summary>
    private void Hintergrund(Func<Task> arbeit, string vorgang)
    {
        if (Volatile.Read(ref _entsorgt) != 0)
            return;

        var aufgabe = Task.Run(async () =>
        {
            try
            {
                await arbeit().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_abbruch.IsCancellationRequested)
            {
            }
            catch (ObjectDisposedException) when (Volatile.Read(ref _entsorgt) != 0)
            {
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Yamtrack: {Vorgang} ist fehlgeschlagen.", vorgang);
            }
        });

        lock (_sperre)
        {
            _laufend.RemoveAll(t => t.IsCompleted);
            _laufend.Add(aufgabe);
        }
    }

    private async Task SpeichernAsync(CancellationToken ct)
    {
        await _speicherSperre.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            WarteschlangenDatei stand;
            lock (_sperre)
                stand = _schlange.AlsDatei();
            await _datei.SchreibenAsync(stand, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // AtomareJsonDatei hat schon geloggt; der nächste Anlass speichert erneut.
        }
        finally
        {
            _speicherSperre.Release();
        }
    }

    /// <summary>Ein Durchgang: sendet der Reihe nach, bis die Warteschlange leer ist oder ein Fehler eine Pause erzwingt.</summary>
    private async Task DurchgangAsync(CancellationToken ct)
    {
        while (true)
        {
            Uri adresse;
            string token;
            ScrobbleBericht? bericht;
            bool freigabePruefen;
            lock (_sperre)
            {
                var basis = YamtrackAdresse.Lesen(_einstellungen.Aktuell.YamtrackAdresse);
                bericht = _schlange.Naechster;
                var bereit = _einstellungen.Aktuell.YamtrackAktiv && basis is not null && _token is not null
                             && (_wartetBis is not { } bis || bis <= _zeit.GetUtcNow());
                if (!bereit || bericht is null)
                {
                    StatusBerechnen(_zeit.GetUtcNow());
                    bericht = null;
                }

                adresse = basis!;
                token = _token!;
                freigabePruefen = _twitchFreigegeben != true;
            }

            if (bericht is null)
            {
                StatusMelden();
                return;
            }

            try
            {
                if (freigabePruefen)
                {
                    var konto = await _client.KontoAbfragenAsync(adresse, token, ct).ConfigureAwait(false);
                    if (!konto.TwitchAktiv)
                        throw new YamtrackFehler(YamtrackFehlerArt.TwitchDeaktiviert, "Twitch ist in Yamtrack nicht aktiviert.");
                    lock (_sperre)
                        _twitchFreigegeben = true;
                }

                await _client.ScrobbelnAsync(adresse, token, bericht, ct).ConfigureAwait(false);
                lock (_sperre)
                {
                    _schlange.Entfernen(bericht);
                    _backoff.Zuruecksetzen();
                    _fehler = null;
                }

                _logger.LogDebug("Yamtrack: {Minuten} min für {Kanal} gemeldet (Sitzung {Sitzung}).", bericht.Minuten, bericht.Login, bericht.SitzungsId);
            }
            catch (YamtrackFehler ex) when (ex.Art == YamtrackFehlerArt.Abgelehnt)
            {
                // Dauerhaft abgelehnt: erneut senden hilft nicht und würde die übrigen Berichte blockieren.
                _logger.LogWarning("Yamtrack hat den Bericht für {Kanal} (Sitzung {Sitzung}, {Minuten} min) verworfen: {Code}.",
                    bericht.Login, bericht.SitzungsId, bericht.Minuten, ex.Code ?? "-");
                lock (_sperre)
                    _schlange.Entfernen(bericht);
            }
            catch (YamtrackFehler ex)
            {
                WiederholungPlanen(ex);
                await SpeichernAsync(ct).ConfigureAwait(false);
                return;
            }

            await SpeichernAsync(ct).ConfigureAwait(false);
        }
    }

    private void WiederholungPlanen(YamtrackFehler fehler)
    {
        lock (_sperre)
        {
            var abstand = fehler.Art == YamtrackFehlerArt.Voruebergehend ? _backoff.Naechster() : WartezeitNachKonfigurationsfehler;
            if (fehler.Art == YamtrackFehlerArt.TwitchDeaktiviert)
                _twitchFreigegeben = false;
            _fehler = fehler.Message;
            var jetzt = _zeit.GetUtcNow();
            _wartetBis = jetzt + abstand;
            _wiederholung ??= _zeit.CreateTimer(_ => WiederholungFaellig(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _wiederholung.Change(abstand, Timeout.InfiniteTimeSpan);
            StatusBerechnen(jetzt);
            _logger.LogInformation("Yamtrack: {Fehler} Neuer Versuch in {Sekunden:0} s; {Anzahl} Berichte warten.", fehler.Message, abstand.TotalSeconds, _schlange.Anzahl);
        }

        StatusMelden();
    }

    private void WiederholungFaellig()
    {
        lock (_sperre)
            _wartetBis = null;
        SendenAnstossen();
    }

    /// <summary>Berechnet den Status neu. Unter der Sperre.</summary>
    private void StatusBerechnen(DateTimeOffset jetzt)
    {
        var e = _einstellungen.Aktuell;
        var ausstehend = _schlange.Anzahl;
        var zusatz = ausstehend == 1 ? " · 1 Bericht wartet" : ausstehend > 1 ? $" · {ausstehend} Berichte warten" : string.Empty;
        _status = !e.YamtrackAktiv
            ? new YamtrackStatus(YamtrackZustand.Aus, "Yamtrack aus", ausstehend)
            : YamtrackAdresse.Lesen(e.YamtrackAdresse) is null || _token is null
                ? new YamtrackStatus(YamtrackZustand.NichtEingerichtet, "Yamtrack: Adresse oder Token fehlt (Einstellungen › Zugangsdaten)", ausstehend)
                : _fehler is not null
                    ? new YamtrackStatus(YamtrackZustand.Fehler, $"{_fehler.TrimEnd('.')}{zusatz}", ausstehend)
                    : ausstehend > 0
                        ? new YamtrackStatus(YamtrackZustand.Wartet, $"Yamtrack: sendet{zusatz}", ausstehend)
                        : new YamtrackStatus(YamtrackZustand.Bereit, ZaehltText(_sitzungen.ZaehlendeStellen(jetzt)), 0);
    }

    private static string ZaehltText(int zaehlend) => zaehlend switch
    {
        0 => "Yamtrack: bereit",
        1 => "Yamtrack: zählt 1 Stream",
        _ => $"Yamtrack: zählt {zaehlend} Streams",
    };

    private void StatusMelden()
    {
        lock (_sperre)
        {
            if (_status == _gemeldet)
                return;
            _gemeldet = _status;
        }

        Ereignisse.Ausloesen(StatusGeaendert, this, _logger);
    }

    /// <summary>Für Tests: ob das Profilbild eines Kanals schon nachgeschlagen wurde.</summary>
    internal bool KenntProfilbild(string kanalId)
    {
        lock (_sperre)
            return _profilbilder.ContainsKey(kanalId);
    }

    /// <summary>Profilbild aus dem Cache; wird unter der Sperre aus <see cref="ZuschauSitzungen"/> gerufen.</summary>
    private string? Profilbild(string kanalId) => _profilbilder.GetValueOrDefault(kanalId);

    /// <summary>Holt fehlende Profilbilder der offenen Kanäle über Helix, damit schon der erste Bericht sie enthält.</summary>
    private void BilderVorladen()
    {
        List<string> fehlend;
        lock (_sperre)
        {
            if (!Erfasst() || _zeit.GetUtcNow() < _bildPauseBis)
                return;
            fehlend = _letzteStellen.Select(s => s.Kanal.Id)
                .Where(id => !_profilbilder.ContainsKey(id) && !_bilderInArbeit.Contains(id))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (fehlend.Count == 0)
                return;
            _bilderInArbeit.UnionWith(fehlend);
        }

        Hintergrund(() => BilderLadenAsync(fehlend), "Profilbilder laden");
    }

    private async Task BilderLadenAsync(List<string> kanalIds)
    {
        try
        {
            var nutzer = await _helix.NutzerNachIdAsync(kanalIds, _abbruch.Token).ConfigureAwait(false);
            lock (_sperre)
            {
                foreach (var id in kanalIds)
                    _profilbilder[id] = nutzer.FirstOrDefault(n => n.Id == id)?.Profilbild?.AbsoluteUri;
            }
        }
        catch (Exception ex) when (ex is TwitchFehler or HttpRequestException)
        {
            // Ohne Twitch-Anmeldung oder Netz geht der Bericht ohne Bild raus; später erneut versuchen.
            _logger.LogDebug(ex, "Profilbilder für Yamtrack ließen sich nicht laden.");
            lock (_sperre)
                _bildPauseBis = _zeit.GetUtcNow() + BildPause;
        }
        finally
        {
            lock (_sperre)
                _bilderInArbeit.ExceptWith(kanalIds);
        }
    }
}
