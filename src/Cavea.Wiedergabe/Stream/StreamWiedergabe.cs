using System.Threading.Channels;
using Cavea.Core.Einstellungen;
using Cavea.Core.Gemeinsam;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Cavea.Wiedergabe.Mpv;
using Cavea.Wiedergabe.Streamlink;
using Microsoft.Extensions.Logging;
using Lautstaerkebereich = Cavea.Core.Einstellungen.Lautstaerke;

namespace Cavea.Wiedergabe.Stream;

/// <summary>
/// Ein Stream im eingebetteten mpv: startet Streamlink, lässt mpv dessen lokale Adresse abspielen und startet beides
/// nach einem Abbruch mit wachsendem Abstand neu (siehe <see cref="WachsenderAbstand"/>), außer der Kanal ist offline
/// oder die Wiedergabe wurde freigegeben.
/// </summary>
/// <remarks>
/// Alle Abläufe laufen nacheinander über ein Postfach auf einem Hintergrund-Thread: Aufrufe, Signale von mpv, das
/// Ende von Streamlink und Zeitgeber werden dort als Nachrichten verarbeitet. Die öffentlichen Eigenschaften lesen
/// einen gesperrten Schnappschuss, <see cref="ZustandGeaendert"/> kommt vom Postfach-Thread.
/// </remarks>
public sealed class StreamWiedergabe : IStreamWiedergabe
{
    /// <summary>Spielte der Stream so lange, zählen frühere Fehlschläge für den Abstand nicht mehr.</summary>
    internal static readonly TimeSpan StabilNach = TimeSpan.FromMinutes(1);

    private const string StandardQualitaet = "best";

    private readonly IStreamlinkStarter _streamlink;
    private readonly IMpvPlayerFabrik _mpvFabrik;
    private readonly IEinstellungen _einstellungen;
    private readonly ILogger _logger;
    private readonly TimeProvider _zeit;
    private readonly Channel<Nachricht> _postfach = Channel.CreateUnbounded<Nachricht>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _lebensdauer = new();
    private readonly TaskCompletionSource _freigabe = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _steuerung;
    private readonly Lock _sperre = new();

    // Gehören der Steuerung und werden nur im Postfach-Thread angefasst.
    private readonly MpvLage _lage = new();
    private IMpvPlayer? _player;
    private int _playerNummer;
    private int _letztePlayerNummer;
    private nint _fenster;
    private IStreamlinkSitzung? _sitzung;
    private CancellationTokenSource? _versuchAbbruch;
    private int _versuch;
    private int _geladenerVersuch;
    private bool _abbruchBehandelt;
    private ITimer? _neustartUhr;
    private int _fehlschlaege;
    private DateTimeOffset? _spieltSeit;
    private bool _qualitaetenAbfrageLaeuft;
    private bool _beendet;

    // Öffentlicher Schnappschuss, unter _sperre.
    private WiedergabeZustand _zustand = WiedergabeZustand.Wartet;
    private string? _fehlermeldung;
    private string _qualitaet;
    private IReadOnlyList<string> _verfuegbareQualitaeten = [];
    private int _lautstaerke;
    private bool _stumm;
    private bool _sichtbar = true;

    private volatile IMpvKlickZiel? _klickZiel;
    private int _gestartet;
    private int _freigegeben;

    internal StreamWiedergabe(
        Kanal kanal, IStreamlinkStarter streamlink, IMpvPlayerFabrik mpvFabrik, IEinstellungen einstellungen, ILogger logger, TimeProvider zeit)
    {
        ArgumentNullException.ThrowIfNull(kanal);
        ArgumentNullException.ThrowIfNull(streamlink);
        ArgumentNullException.ThrowIfNull(mpvFabrik);
        ArgumentNullException.ThrowIfNull(einstellungen);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(zeit);
        TwitchLogin.Pruefen(kanal.Login);

        Kanal = kanal;
        _streamlink = streamlink;
        _mpvFabrik = mpvFabrik;
        _einstellungen = einstellungen;
        _logger = logger;
        _zeit = zeit;

        var aktuell = einstellungen.Aktuell;
        _qualitaet = QualitaetOderStandard(aktuell.Qualitaet);
        _lautstaerke = Lautstaerkebereich.Begrenzen(aktuell.Lautstaerke);
        _steuerung = Task.Run(SteuernAsync);
    }

    public Kanal Kanal { get; }

    public WiedergabeZustand Zustand
    {
        get
        {
            lock (_sperre)
                return _zustand;
        }
    }

    public string? Fehlermeldung
    {
        get
        {
            lock (_sperre)
                return _fehlermeldung;
        }
    }

    public string Qualitaet
    {
        get
        {
            lock (_sperre)
                return _qualitaet;
        }
    }

    public IReadOnlyList<string> VerfuegbareQualitaeten
    {
        get
        {
            lock (_sperre)
                return _verfuegbareQualitaeten;
        }
    }

    /// <summary>
    /// Bei jeder Änderung von <see cref="Zustand"/>, <see cref="Fehlermeldung"/>, <see cref="Qualitaet"/> oder
    /// <see cref="VerfuegbareQualitaeten"/>; kommt auf einem Hintergrund-Thread.
    /// </summary>
    public event EventHandler? ZustandGeaendert;

    /// <summary>
    /// <see cref="Lautstaerkebereich.Min"/> bis <see cref="Lautstaerkebereich.Max"/>; Werte außerhalb werden beschnitten.
    /// Startwert aus den Einstellungen.
    /// </summary>
    public int Lautstaerke
    {
        get
        {
            lock (_sperre)
                return _lautstaerke;
        }

        set
        {
            var neu = Lautstaerkebereich.Begrenzen(value);
            lock (_sperre)
            {
                if (_lautstaerke == neu)
                    return;
                _lautstaerke = neu;
            }

            Senden(new TonNachricht());
        }
    }

    public bool Stumm
    {
        get
        {
            lock (_sperre)
                return _stumm;
        }

        set
        {
            lock (_sperre)
            {
                if (_stumm == value)
                    return;
                _stumm = value;
            }

            Senden(new TonNachricht());
        }
    }

    /// <summary>
    /// false wählt in mpv die Videospur ab (<c>vid=no</c>): Es wird nichts mehr dekodiert, Ton und Verbindung laufen
    /// weiter. true wählt sie wieder (<c>vid=auto</c>). Auch vor dem Start setzbar; gilt dann schon beim Anlegen von mpv.
    /// </summary>
    public bool Sichtbar
    {
        get
        {
            lock (_sperre)
                return _sichtbar;
        }

        set
        {
            lock (_sperre)
            {
                if (_sichtbar == value)
                    return;
                _sichtbar = value;
            }

            Senden(new BildNachricht());
        }
    }

    /// <summary>
    /// Wartet bei Bedarf auf das Fensterhandle, legt mpv darin an und startet den ersten Versuch. Kehrt zurück, sobald
    /// der Start angestoßen ist; Erfolg oder Fehler meldet <see cref="Zustand"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">Beim zweiten Aufruf.</exception>
    public async Task StartenAsync(IMpvFenster fenster, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(fenster);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _freigegeben) != 0, this);
        if (Interlocked.Exchange(ref _gestartet, 1) != 0)
            throw new InvalidOperationException("Die Wiedergabe wurde bereits gestartet.");

        nint handle;
        try
        {
            handle = await FensterhandleAbwartenAsync(fenster, ct);
        }
        catch
        {
            Volatile.Write(ref _gestartet, 0);
            throw;
        }

        _klickZiel = fenster as IMpvKlickZiel;
        var fertig = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ObjectDisposedException.ThrowIf(!_postfach.Writer.TryWrite(new StartNachricht(handle, fertig)), this);
        await fertig.Task.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Wechselt die Qualität; Streamlink startet dafür neu.</summary>
    /// <exception cref="ArgumentException">Bei einer unzulässigen Qualitätsangabe.</exception>
    public Task QualitaetSetzenAsync(string qualitaet, CancellationToken ct) =>
        NeuStartenAsync(StreamlinkArgumente.QualitaetPruefen(qualitaet), ct);

    /// <summary>Beendet Streamlink und die mpv-Wiedergabe und startet beides sofort neu, auch aus Offline oder Fehler.</summary>
    public Task NeuStartenAsync(CancellationToken ct) => NeuStartenAsync(null, ct);

    /// <summary>Beendet Streamlink und mpv und wartet, bis mpv das Fenster nicht mehr benutzt.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _freigegeben, 1) == 0 && !_postfach.Writer.TryWrite(new BeendenNachricht()))
            _freigabe.TrySetResult();

        await _freigabe.Task.ConfigureAwait(false);
        await _steuerung.ConfigureAwait(false);
    }

    /// <summary>Für Tests: wartet, bis alle bis jetzt eingegangenen Nachrichten verarbeitet sind.</summary>
    internal async Task LeerlaufAbwartenAsync()
    {
        var fertig = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_postfach.Writer.TryWrite(new LeerlaufNachricht(fertig)))
            await fertig.Task.ConfigureAwait(false);
    }

    private async Task NeuStartenAsync(string? qualitaet, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _freigegeben) != 0, this);
        var fertig = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ObjectDisposedException.ThrowIf(!_postfach.Writer.TryWrite(new NeuStartenNachricht(qualitaet, fertig)), this);
        await fertig.Task.WaitAsync(ct).ConfigureAwait(false);
    }

    private static async Task<nint> FensterhandleAbwartenAsync(IMpvFenster fenster, CancellationToken ct)
    {
        if (fenster.Fensterhandle != 0)
            return fenster.Fensterhandle;

        var erzeugt = new TaskCompletionSource<nint>(TaskCreationOptions.RunContinuationsAsynchronously);
        void HandleErzeugt(object? sender, EventArgs e)
        {
            if (fenster.Fensterhandle != 0)
                erzeugt.TrySetResult(fenster.Fensterhandle);
        }

        fenster.HandleErzeugt += HandleErzeugt;
        try
        {
            HandleErzeugt(fenster, EventArgs.Empty);
            using (ct.Register(() => erzeugt.TrySetCanceled(ct)))
                return await erzeugt.Task;
        }
        finally
        {
            fenster.HandleErzeugt -= HandleErzeugt;
        }
    }

    private async Task SteuernAsync()
    {
        await foreach (var nachricht in _postfach.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                await VerarbeitenAsync(nachricht).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Unerwarteter Fehler in der Wiedergabe von {Kanal}.", Kanal.Login);
                if (!_beendet)
                    ZustandSetzen(WiedergabeZustand.Fehler, "Unerwarteter Fehler in der Wiedergabe.");
            }
            finally
            {
                if (nachricht is Auftrag auftrag)
                    auftrag.Fertig.TrySetResult();
            }
        }

        _lebensdauer.Dispose();
    }

    private async Task VerarbeitenAsync(Nachricht nachricht)
    {
        switch (nachricht)
        {
            case StartNachricht start:
                Starten(start.Fenster);
                break;
            case SitzungBereitNachricht bereit:
                await SitzungUebernehmenAsync(bereit.Versuch, bereit.Sitzung).ConfigureAwait(false);
                break;
            case SitzungGescheitertNachricht gescheitert:
                StartGescheitert(gescheitert.Versuch, gescheitert.Fehler);
                break;
            case SitzungBeendetNachricht beendet:
                await SitzungBeendetAsync(beendet.Versuch, beendet.Ende).ConfigureAwait(false);
                break;
            case MpvNachricht mpv:
                await MpvSignalVerarbeitenAsync(mpv.Player, mpv.Signal).ConfigureAwait(false);
                break;
            case NeustartFaelligNachricht faellig:
                NeustartFaellig(faellig.Versuch);
                break;
            case QualitaetenNachricht qualitaeten:
                QualitaetenUebernehmen(qualitaeten.Qualitaeten);
                break;
            case NeuStartenNachricht neu:
                await NeuStartenVerarbeitenAsync(neu.Qualitaet).ConfigureAwait(false);
                break;
            case TonNachricht:
                TonAnwenden();
                break;
            case BildNachricht:
                BildAnwenden();
                break;
            case BeendenNachricht:
                await BeendenAsync().ConfigureAwait(false);
                break;
        }
    }

    private void Starten(nint fenster)
    {
        if (_beendet)
            return;
        _fenster = fenster;
        _logger.LogInformation("Wiedergabe von {Kanal} startet in {Qualitaet}.", Kanal.Login, Qualitaet);
        VersuchStarten();
    }

    private void VersuchStarten()
    {
        NeustartUhrStoppen();
        VersuchAbbrechen();
        var versuch = ++_versuch;
        _abbruchBehandelt = false;
        if (!PlayerSicherstellen())
            return;

        ZustandSetzen(WiedergabeZustand.Startet);
        var einstellungen = _einstellungen.Aktuell;
        var auftrag = new StreamlinkAuftrag(Kanal.Login, Qualitaet, einstellungen.NiedrigeLatenz, einstellungen.StreamlinkPfad);
        var abbruch = CancellationTokenSource.CreateLinkedTokenSource(_lebensdauer.Token);
        _versuchAbbruch = abbruch;
        _ = Task.Run(() => SitzungStartenAsync(versuch, auftrag, abbruch.Token), CancellationToken.None);
    }

    private async Task SitzungStartenAsync(int versuch, StreamlinkAuftrag auftrag, CancellationToken ct)
    {
        try
        {
            var sitzung = await _streamlink.StartenAsync(auftrag, ct).ConfigureAwait(false);
            if (!_postfach.Writer.TryWrite(new SitzungBereitNachricht(versuch, sitzung)))
                await sitzung.DisposeAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Ein neuerer Versuch oder die Freigabe hat diesen Start abgelöst.
        }
        catch (Exception e)
        {
            _postfach.Writer.TryWrite(new SitzungGescheitertNachricht(versuch, e));
        }
    }

    private bool PlayerSicherstellen()
    {
        if (_player is not null)
            return true;

        var nummer = ++_letztePlayerNummer;
        var (lautstaerke, stumm) = TonLesen();
        var start = new MpvStart(_einstellungen.Aktuell.NiedrigeLatenz, lautstaerke, stumm, Sichtbar);
        try
        {
            _player = _mpvFabrik.Erzeugen(_fenster, start, signal => SignalEmpfangen(nummer, signal));
            _playerNummer = nummer;
            _lage.Zuruecksetzen();
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // Ohne passende libmpv hilft kein neuer Versuch.
            _logger.LogError(e, "libmpv fehlt oder passt nicht.");
            _abbruchBehandelt = true;
            ZustandSetzen(
                WiedergabeZustand.Fehler,
                "Der Videoplayer fehlt: libmpv-2.dll fehlt oder passt nicht. Lade sie mit tools\\Get-Libmpv.ps1 herunter.");
            return false;
        }
        catch (MpvFehler e)
        {
            _logger.LogError(e, "mpv ließ sich für {Kanal} nicht starten.", Kanal.Login);
            _abbruchBehandelt = true;
            NeustartPlanen("Der Videoplayer ließ sich nicht starten.");
            return false;
        }
    }

    /// <summary>Kommt auf dem mpv-Ereignis-Thread; Klicks gehen direkt ans Fenster, alles andere ins Postfach.</summary>
    private void SignalEmpfangen(int playerNummer, MpvSignal signal)
    {
        if (signal is MpvKlick klick)
        {
            var ziel = _klickZiel;
            if (klick.Doppelt)
                ziel?.DoppelklickMelden();
            else
                ziel?.KlickMelden();
            return;
        }

        _postfach.Writer.TryWrite(new MpvNachricht(playerNummer, signal));
    }

    private async Task SitzungUebernehmenAsync(int versuch, IStreamlinkSitzung sitzung)
    {
        if (_beendet || versuch != _versuch || _abbruchBehandelt || _sitzung is not null || _player is null)
        {
            await sitzung.DisposeAsync().ConfigureAwait(false);
            return;
        }

        VersuchAbbrechen();
        _sitzung = sitzung;
        _ = sitzung.Ende.ContinueWith(
            ende => _postfach.Writer.TryWrite(new SitzungBeendetNachricht(versuch, ende.IsCompletedSuccessfully ? ende.Result : new StreamlinkEnde(-1, null))),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        _lage.Zuruecksetzen();
        _geladenerVersuch = versuch;
        try
        {
            _player.Laden(sitzung.Adresse);
        }
        catch (MpvFehler e)
        {
            _logger.LogError(e, "mpv konnte {Adresse} nicht laden.", sitzung.Adresse);
            await AbbrechenAsync("Der Videoplayer konnte den Stream nicht öffnen.").ConfigureAwait(false);
            return;
        }

        QualitaetenAbfragen(erzwingen: false);
    }

    private void StartGescheitert(int versuch, Exception fehler)
    {
        if (_beendet || versuch != _versuch || _abbruchBehandelt)
            return;

        _abbruchBehandelt = true;
        VersuchAbbrechen();
        switch (fehler)
        {
            case StreamlinkFehler { Art: StreamlinkFehlerArt.Offline } offline:
                _logger.LogInformation("{Kanal} sendet nicht ({Detail}).", Kanal.Login, offline.Detail);
                _fehlschlaege = 0;
                _spieltSeit = null;
                ZustandSetzen(WiedergabeZustand.Offline, $"{Kanal.Anzeigename} sendet gerade nicht.");
                break;
            case StreamlinkFehler { NeustartSinnvoll: false } endgueltig:
                _logger.LogWarning("Wiedergabe von {Kanal} gescheitert: {Meldung} ({Detail})", Kanal.Login, endgueltig.Message, endgueltig.Detail);
                ZustandSetzen(WiedergabeZustand.Fehler, endgueltig.Message);
                if (endgueltig.Art == StreamlinkFehlerArt.QualitaetNichtVerfuegbar)
                    QualitaetenAbfragen(erzwingen: true);
                break;
            case StreamlinkFehler voruebergehend:
                _logger.LogWarning("Streamlink für {Kanal} gescheitert: {Meldung} ({Detail})", Kanal.Login, voruebergehend.Message, voruebergehend.Detail);
                NeustartPlanen(voruebergehend.Message);
                break;
            default:
                _logger.LogError(fehler, "Streamlink für {Kanal} ließ sich nicht starten.", Kanal.Login);
                NeustartPlanen("Streamlink ließ sich nicht starten.");
                break;
        }
    }

    private async Task SitzungBeendetAsync(int versuch, StreamlinkEnde ende)
    {
        if (_beendet || versuch != _versuch || _sitzung is null || _abbruchBehandelt)
            return;
        await AbbrechenAsync(ende.Fehler?.Message ?? "Der Stream wurde beendet.").ConfigureAwait(false);
    }

    private async Task MpvSignalVerarbeitenAsync(int playerNummer, MpvSignal signal)
    {
        if (_beendet || playerNummer != _playerNummer)
            return;

        if (signal is MpvBeendet)
        {
            var player = _player;
            _player = null;
            _playerNummer = 0;
            if (player is not null)
                await player.DisposeAsync().ConfigureAwait(false);
            if (!_abbruchBehandelt)
                await AbbrechenAsync("Der Videoplayer wurde unerwartet beendet.").ConfigureAwait(false);
            return;
        }

        // Signale gestoppter Dateien (etwa END_FILE mit Grund Stop nach einem Neustart) zählen nicht.
        if (_sitzung is null || _geladenerVersuch != _versuch || _abbruchBehandelt)
            return;

        switch (signal)
        {
            case MpvDateiende { Grund: MpvEndeGrund.Eof }:
            case MpvEigenschaftGeaendert { Name: "eof-reached", Wert: true }:
                await AbbrechenAsync("Der Stream ist abgebrochen.").ConfigureAwait(false);
                return;
            case MpvDateiende { Grund: MpvEndeGrund.Error } ende:
                await AbbrechenAsync($"Der Videoplayer konnte den Stream nicht abspielen ({ende.Fehler}).").ConfigureAwait(false);
                return;
            case MpvBefehlFehlgeschlagen fehlgeschlagen:
                _logger.LogWarning("mpv-Befehl {Befehl} für {Kanal} gescheitert: {Fehler}", fehlgeschlagen.Befehl, Kanal.Login, fehlgeschlagen.Fehler);
                if (fehlgeschlagen.Befehl == "loadfile")
                    await AbbrechenAsync("Der Videoplayer konnte den Stream nicht öffnen.").ConfigureAwait(false);
                return;
        }

        _lage.Anwenden(signal);
        ZustandAusLageUebernehmen();
    }

    private void ZustandAusLageUebernehmen()
    {
        var neu = _lage.Zustand;
        if (neu != WiedergabeZustand.Spielt)
        {
            ZustandSetzen(neu);
            return;
        }

        if (Zustand != WiedergabeZustand.Spielt && _spieltSeit is null)
        {
            _spieltSeit = _zeit.GetUtcNow();
            _logger.LogInformation("{Kanal} spielt.", Kanal.Login);
        }

        ZustandSetzen(WiedergabeZustand.Spielt, null);
    }

    /// <summary>Beendet den laufenden Versuch und plant den nächsten; ein zweiter Abbruch desselben Versuchs zählt nicht.</summary>
    private async Task AbbrechenAsync(string meldung)
    {
        if (_abbruchBehandelt)
            return;
        _abbruchBehandelt = true;
        _logger.LogWarning("Wiedergabe von {Kanal} abgebrochen: {Meldung}", Kanal.Login, meldung);
        await SitzungBeendenAsync().ConfigureAwait(false);
        NeustartPlanen(meldung);
    }

    private async Task SitzungBeendenAsync()
    {
        VersuchAbbrechen();
        if (_geladenerVersuch != 0)
        {
            _geladenerVersuch = 0;
            MpvAufrufen(player => player.Anhalten());
        }

        var sitzung = _sitzung;
        _sitzung = null;
        if (sitzung is not null)
            await sitzung.DisposeAsync().ConfigureAwait(false);
        _lage.Zuruecksetzen();
    }

    private void NeustartPlanen(string meldung)
    {
        var jetzt = _zeit.GetUtcNow();
        if (_spieltSeit is { } seit && jetzt - seit >= StabilNach)
            _fehlschlaege = 0;
        _spieltSeit = null;
        _fehlschlaege++;

        var abstand = WachsenderAbstand.Fuer(_fehlschlaege);
        var versuch = _versuch;
        NeustartUhrStoppen();
        _neustartUhr = _zeit.CreateTimer(_ => _postfach.Writer.TryWrite(new NeustartFaelligNachricht(versuch)), null, abstand, Timeout.InfiniteTimeSpan);
        _logger.LogInformation("Neuer Versuch für {Kanal} in {Sekunden} s ({Anzahl}. Fehlschlag in Folge).", Kanal.Login, (int)abstand.TotalSeconds, _fehlschlaege);
        var satz = meldung.TrimEnd();
        if (!satz.EndsWith('.') && !satz.EndsWith('!') && !satz.EndsWith('?'))
            satz += ".";
        ZustandSetzen(WiedergabeZustand.Fehler, $"{satz} Neuer Versuch in {(int)abstand.TotalSeconds} Sekunden.");
    }

    private void NeustartFaellig(int versuch)
    {
        if (_beendet || versuch != _versuch || _neustartUhr is null)
            return;
        VersuchStarten();
    }

    private async Task NeuStartenVerarbeitenAsync(string? qualitaet)
    {
        if (_beendet)
            return;

        if (qualitaet is not null)
        {
            bool geaendert;
            lock (_sperre)
            {
                geaendert = _qualitaet != qualitaet;
                _qualitaet = qualitaet;
            }

            if (geaendert)
                GeaendertMelden();
        }

        _logger.LogInformation("Neustart von {Kanal} in {Qualitaet} angefordert.", Kanal.Login, Qualitaet);
        NeustartUhrStoppen();
        _abbruchBehandelt = true;
        await SitzungBeendenAsync().ConfigureAwait(false);
        _fehlschlaege = 0;
        _spieltSeit = null;
        if (_fenster != 0)
            VersuchStarten();
    }

    private void TonAnwenden()
    {
        var (lautstaerke, stumm) = TonLesen();
        MpvAufrufen(player =>
        {
            player.LautstaerkeSetzen(lautstaerke);
            player.StummSetzen(stumm);
        });
    }

    /// <summary>Gibt <see cref="Sichtbar"/> an mpv weiter; ohne Player gilt der Wert beim nächsten Anlegen.</summary>
    private void BildAnwenden()
    {
        var sichtbar = Sichtbar;
        _logger.LogDebug("Video von {Kanal} {Schaltung}.", Kanal.Login, sichtbar ? "an" : "aus");
        MpvAufrufen(player => player.VideoSetzen(sichtbar));
    }

    private void QualitaetenAbfragen(bool erzwingen)
    {
        if (_qualitaetenAbfrageLaeuft || (!erzwingen && VerfuegbareQualitaeten.Count > 0))
            return;

        _qualitaetenAbfrageLaeuft = true;
        var programm = _einstellungen.Aktuell.StreamlinkPfad;
        var ct = _lebensdauer.Token;
        _ = Task.Run(
            async () =>
            {
                IReadOnlyList<string> qualitaeten = [];
                try
                {
                    qualitaeten = await _streamlink.QualitaetenAsync(Kanal.Login, programm, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception e)
                {
                    _logger.LogWarning(e, "Die Qualitäten von {Kanal} ließen sich nicht ermitteln.", Kanal.Login);
                }

                _postfach.Writer.TryWrite(new QualitaetenNachricht(qualitaeten));
            },
            CancellationToken.None);
    }

    private void QualitaetenUebernehmen(IReadOnlyList<string> qualitaeten)
    {
        _qualitaetenAbfrageLaeuft = false;
        if (qualitaeten.Count == 0)
            return;

        lock (_sperre)
        {
            if (_verfuegbareQualitaeten.SequenceEqual(qualitaeten, StringComparer.Ordinal))
                return;
            _verfuegbareQualitaeten = qualitaeten;
        }

        GeaendertMelden();
    }

    private async Task BeendenAsync()
    {
        if (!_beendet)
        {
            _beendet = true;
            _logger.LogInformation("Wiedergabe von {Kanal} wird beendet.", Kanal.Login);
            NeustartUhrStoppen();
            await _lebensdauer.CancelAsync().ConfigureAwait(false);

            // Erst mpv, dann Streamlink: So liest mpv nicht mehr von einem Server, der gerade verschwindet.
            var player = _player;
            _player = null;
            _playerNummer = 0;
            if (player is not null)
                await player.DisposeAsync().ConfigureAwait(false);
            await SitzungBeendenAsync().ConfigureAwait(false);

            ZustandSetzen(WiedergabeZustand.Beendet, null);
            _postfach.Writer.TryComplete();
        }

        _freigabe.TrySetResult();
    }

    private void VersuchAbbrechen()
    {
        if (_versuchAbbruch is null)
            return;
        _versuchAbbruch.Cancel();
        _versuchAbbruch.Dispose();
        _versuchAbbruch = null;
    }

    private void NeustartUhrStoppen()
    {
        _neustartUhr?.Dispose();
        _neustartUhr = null;
    }

    private void MpvAufrufen(Action<IMpvPlayer> aufruf)
    {
        if (_player is null)
            return;
        try
        {
            aufruf(_player);
        }
        catch (MpvFehler e)
        {
            _logger.LogWarning(e, "mpv-Aufruf für {Kanal} gescheitert.", Kanal.Login);
        }
    }

    private (int Lautstaerke, bool Stumm) TonLesen()
    {
        lock (_sperre)
            return (_lautstaerke, _stumm);
    }

    private void ZustandSetzen(WiedergabeZustand zustand)
    {
        string? meldung;
        lock (_sperre)
            meldung = _fehlermeldung;
        ZustandSetzen(zustand, meldung);
    }

    private void ZustandSetzen(WiedergabeZustand zustand, string? fehlermeldung)
    {
        lock (_sperre)
        {
            if (_zustand == zustand && _fehlermeldung == fehlermeldung)
                return;
            _zustand = zustand;
            _fehlermeldung = fehlermeldung;
        }

        _logger.LogDebug("{Kanal}: {Zustand} {Fehlermeldung}", Kanal.Login, zustand, fehlermeldung);
        GeaendertMelden();
    }

    private void GeaendertMelden() => Ereignisse.Ausloesen(ZustandGeaendert, this, _logger);

    private void Senden(Nachricht nachricht) => _postfach.Writer.TryWrite(nachricht);

    private string QualitaetOderStandard(string qualitaet)
    {
        try
        {
            return StreamlinkArgumente.QualitaetPruefen(qualitaet);
        }
        catch (ArgumentException)
        {
            _logger.LogWarning("Die eingestellte Qualität „{Qualitaet}“ ist ungültig; es gilt {Standard}.", qualitaet, StandardQualitaet);
            return StandardQualitaet;
        }
    }

    private abstract record Nachricht;

    /// <summary>Nachricht, deren Absender auf die Verarbeitung wartet.</summary>
    private abstract record Auftrag(TaskCompletionSource Fertig) : Nachricht;

    private sealed record StartNachricht(nint Fenster, TaskCompletionSource Fertig) : Auftrag(Fertig);

    private sealed record NeuStartenNachricht(string? Qualitaet, TaskCompletionSource Fertig) : Auftrag(Fertig);

    private sealed record LeerlaufNachricht(TaskCompletionSource Fertig) : Auftrag(Fertig);

    private sealed record SitzungBereitNachricht(int Versuch, IStreamlinkSitzung Sitzung) : Nachricht;

    private sealed record SitzungGescheitertNachricht(int Versuch, Exception Fehler) : Nachricht;

    private sealed record SitzungBeendetNachricht(int Versuch, StreamlinkEnde Ende) : Nachricht;

    private sealed record MpvNachricht(int Player, MpvSignal Signal) : Nachricht;

    private sealed record NeustartFaelligNachricht(int Versuch) : Nachricht;

    private sealed record QualitaetenNachricht(IReadOnlyList<string> Qualitaeten) : Nachricht;

    private sealed record TonNachricht : Nachricht;

    private sealed record BildNachricht : Nachricht;

    private sealed record BeendenNachricht : Nachricht;
}
