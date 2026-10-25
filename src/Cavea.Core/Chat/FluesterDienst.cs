using System.Text.Json;
using System.Threading.Channels;
using Cavea.Core.Gemeinsam;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Chat;

/// <summary>
/// Flüstern: Empfang über den EventSub-WebSocket (<c>user.whisper.message</c>), Senden über Helix.
/// </summary>
/// <remarks>
/// Nach <c>session_welcome</c> abonniert der Dienst sofort (Twitch schließt sonst nach zehn Sekunden). Bleiben Nachrichten
/// länger als <c>keepalive_timeout_seconds</c> aus, gilt die Verbindung als tot. Bei <c>session_reconnect</c> baut der
/// Dienst die neue Verbindung auf, liest die alte bis zum Willkommen der neuen weiter und schließt sie dann; die
/// Abonnements wandern mit. Doppelt zugestellte Nachrichten erkennt er an <c>message_id</c>.
/// Starten und Stoppen laufen nacheinander: Ein Start wartet, bis eine laufende Beendigung abgeschlossen ist.
/// </remarks>
internal sealed class FluesterDienst : IFluesterDienst
{
    internal const string AboTyp = "user.whisper.message";
    internal const string AboVersion = "1";

    internal static readonly TimeSpan Willkommensfrist = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan StandardKeepalive = TimeSpan.FromSeconds(10);

    /// <summary>Spielraum auf das Keepalive-Intervall für Netzlaufzeiten.</summary>
    internal static readonly TimeSpan KeepaliveZuschlag = TimeSpan.FromSeconds(5);

    internal static readonly TimeSpan Verbindungsfrist = TimeSpan.FromSeconds(20);
    internal static readonly TimeSpan BackoffBasis = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan BackoffMaximum = TimeSpan.FromMinutes(2);

    /// <summary>Protokolleintrag (Trace), sobald die Verbindungsschleife auf die nächste EventSub-Nachricht wartet.</summary>
    internal static readonly EventId Lesebereit = new(1, "FluesterLesebereit");

    private const int GemerkteNachrichtIds = 1000;

    private readonly ITwitchAnmeldung _anmeldung;
    private readonly IHelixClient _helix;
    private readonly IWebSocketFabrik _fabrik;
    private readonly TimeProvider _zeit;
    private readonly ILogger<FluesterDienst> _logger;
    private readonly Backoff _backoff;
    private readonly Lock _sperre = new();

    /// <summary>Starten und Stoppen nacheinander, damit sich alte und neue Schleife nie überlappen.</summary>
    private readonly SemaphoreSlim _steuerSperre = new(1, 1);

    // Nur von der Verbindungsschleife benutzt.
    private readonly HashSet<string> _gesehen = new(StringComparer.Ordinal);
    private readonly Queue<string> _gesehenReihenfolge = new();

    private VerbindungsZustand _zustand = VerbindungsZustand.Getrennt;
    private CancellationTokenSource? _stopp;
    private Task _schleife = Task.CompletedTask;
    private Task _anmeldewechsel = Task.CompletedTask;
    private TaskCompletionSource _ersterVersuch = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _gestartetAls;
    private bool _verworfen;

    public FluesterDienst(
        ITwitchAnmeldung anmeldung,
        IHelixClient helix,
        IWebSocketFabrik fabrik,
        TimeProvider zeit,
        ILogger<FluesterDienst> logger)
    {
        _anmeldung = anmeldung;
        _helix = helix;
        _fabrik = fabrik;
        _zeit = zeit;
        _logger = logger;
        _backoff = new Backoff(BackoffBasis, BackoffMaximum);
        _anmeldung.ZugangGeaendert += ZugangGeaendert;
    }

    public VerbindungsZustand Zustand
    {
        get
        {
            lock (_sperre)
                return _zustand;
        }
    }

    public event EventHandler? ZustandGeaendert;

    public event EventHandler<Fluesternachricht>? Empfangen;

    /// <summary>Wartet, bis das Abonnement steht oder der erste Versuch am Netz scheitert (dann läuft der Neuaufbau weiter).</summary>
    /// <exception cref="TwitchFehler">Ohne Anmeldung, bei fehlenden Berechtigungen oder wenn Twitch das Abonnement ablehnt.</exception>
    public async Task StartenAsync(CancellationToken ct)
    {
        var zugang = _anmeldung.Zugang;
        if (zugang is null || _anmeldung.Zustand != AnmeldeZustand.Angemeldet)
            throw new TwitchAnmeldeFehler("Für Flüsternachrichten ist eine Twitch-Anmeldung nötig.");

        TaskCompletionSource ersterVersuch;
        var gestartet = false;
        await _steuerSperre.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (_sperre)
            {
                ObjectDisposedException.ThrowIf(_verworfen, this);
                _gestartetAls = zugang.NutzerId;
                if (_stopp is null || _schleife.IsCompleted)
                {
                    _stopp?.Dispose();
                    var stopp = new CancellationTokenSource();
                    _stopp = stopp;
                    var versuch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _ersterVersuch = versuch;
                    _zustand = VerbindungsZustand.Verbindet;
                    _schleife = Task.Run(() => SchleifeAsync(versuch, stopp.Token), CancellationToken.None);
                    gestartet = true;
                }

                ersterVersuch = _ersterVersuch;
            }
        }
        finally
        {
            _steuerSperre.Release();
        }

        if (gestartet)
            Ereignisse.Ausloesen(ZustandGeaendert, this, _logger);
        await ersterVersuch.Task.WaitAsync(ct).ConfigureAwait(false);
    }

    public async Task SendenAsync(string anLogin, string text, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(anLogin);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var ich = _anmeldung.Zugang ?? throw new TwitchAnmeldeFehler("Zum Flüstern ist eine Twitch-Anmeldung nötig.");

        var login = anLogin.Trim().TrimStart('@');
        if (!TwitchLogin.IstGueltig(login))
            throw new TwitchFehler($"„{anLogin}“ ist kein gültiger Twitch-Name.");
        login = login.ToLowerInvariant();

        var empfaenger = (await _helix.NutzerNachLoginAsync([login], ct).ConfigureAwait(false))
            .FirstOrDefault(n => string.Equals(n.Login, login, StringComparison.OrdinalIgnoreCase))
            ?? throw new TwitchFehler($"Einen Twitch-Nutzer „{login}“ gibt es nicht.");

        await _helix.FluesternAsync(empfaenger.Id, text, ct).ConfigureAwait(false);

        // Helix liefert keine Id zurück; die eigene Nachricht bekommt eine lokale.
        var eigene = new Fluesternachricht(
            Guid.NewGuid().ToString("N"),
            new ChatNutzer(ich.NutzerId, ich.Login, ich.Anzeigename, null),
            new ChatNutzer(empfaenger.Id, empfaenger.Login, empfaenger.Anzeigename, null),
            text,
            _zeit.GetUtcNow(),
            IstEigene: true);
        Ereignisse.Ausloesen(Empfangen, this, eigene, _logger);
    }

    public async ValueTask DisposeAsync()
    {
        Task anmeldewechsel;
        lock (_sperre)
        {
            if (_verworfen)
                return;
            _verworfen = true;
            anmeldewechsel = _anmeldewechsel;
        }

        _anmeldung.ZugangGeaendert -= ZugangGeaendert;

        // Erst stoppen: Ein laufender Wechsel wartet sonst auf den ersten Verbindungsversuch. Danach kann er keinen
        // neuen Start mehr auslösen, weil der Dienst schon als verworfen gilt.
        await StoppenAsync().ConfigureAwait(false);
        await anmeldewechsel.ConfigureAwait(false);
    }

    /// <summary>Beendet den Empfang und wartet, bis die Schleife samt Verbindungen zu ist.</summary>
    private async Task StoppenAsync()
    {
        await _steuerSperre.WaitAsync().ConfigureAwait(false);
        try
        {
            CancellationTokenSource? stopp;
            Task schleife;
            lock (_sperre)
            {
                stopp = _stopp;
                schleife = _schleife;
            }

            if (stopp is null)
                return;

            await stopp.CancelAsync().ConfigureAwait(false);
            await schleife.ConfigureAwait(false);
            lock (_sperre)
                _stopp = null;
            stopp.Dispose();
        }
        finally
        {
            _steuerSperre.Release();
        }
    }

    /// <summary>Abmeldung beendet den Empfang, ein anderer Nutzer startet ihn neu.</summary>
    private void ZugangGeaendert(object? sender, EventArgs e)
    {
        var zugang = _anmeldung.Zustand == AnmeldeZustand.Angemeldet ? _anmeldung.Zugang : null;
        lock (_sperre)
        {
            if (_verworfen || _gestartetAls is null || _gestartetAls == zugang?.NutzerId)
                return;
            _gestartetAls = zugang?.NutzerId;

            // Wechsel nacheinander abarbeiten, falls sich die Anmeldung kurz hintereinander mehrfach ändert.
            _anmeldewechsel = _anmeldewechsel
                .ContinueWith(_ => NachAnmeldewechselAsync(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default)
                .Unwrap();
        }
    }

    /// <summary>
    /// Stoppt und startet neu, wenn nach dem Stoppen ein Nutzer empfangen soll. Maßgeblich ist dieser Stand und nicht der
    /// beim Wechsel: Ein <see cref="StartenAsync"/>, das dem Stoppen zuvorkam, geht so nicht verloren.
    /// </summary>
    /// <remarks>Wirft nie; Fehler landen im Protokoll.</remarks>
    private async Task NachAnmeldewechselAsync()
    {
        try
        {
            await StoppenAsync().ConfigureAwait(false);
            bool neuStarten;
            lock (_sperre)
                neuStarten = _gestartetAls is not null && !_verworfen;
            if (neuStarten)
                await StartenAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // Der Dienst wird gerade beendet.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Flüstern konnte nach dem Anmeldewechsel nicht neu gestartet werden.");
        }
    }

    private async Task SchleifeAsync(TaskCompletionSource ersterVersuch, CancellationToken stopp)
    {
        try
        {
            while (!stopp.IsCancellationRequested)
            {
                try
                {
                    await SitzungAsync(ersterVersuch, stopp).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stopp.IsCancellationRequested)
                {
                    break;
                }
                catch (EndgueltigerFehler ex)
                {
                    _logger.LogWarning("Flüstern beendet: {Meldung}", ex.Fehler.Message);
                    ersterVersuch.TrySetException(ex.Fehler);
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Die EventSub-Verbindung für Flüstern ist abgerissen.");
                }

                ZustandSetzen(VerbindungsZustand.WiederVerbinden);
                ersterVersuch.TrySetResult();
                var wartezeit = _backoff.Naechster();
                _logger.LogInformation("Neuer EventSub-Verbindungsversuch in {Sekunden:0.0} s.", wartezeit.TotalSeconds);
                await Task.Delay(wartezeit, _zeit, stopp).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stopp.IsCancellationRequested)
        {
            // Gestoppt.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Der Empfang von Flüsternachrichten ist unerwartet ausgefallen.");
        }
        finally
        {
            ersterVersuch.TrySetResult();
            ZustandSetzen(VerbindungsZustand.Getrennt);
        }
    }

    /// <summary>Eine Sitzung samt etwaiger Serverwechsel; endet nur durch Ausnahme.</summary>
    /// <exception cref="EndgueltigerFehler">Wenn ein Neuversuch sinnlos ist (Widerruf, fehlende Berechtigung).</exception>
    private async Task SitzungAsync(TaskCompletionSource ersterVersuch, CancellationToken stopp)
    {
        var nutzerId = _anmeldung.Zugang?.NutzerId
            ?? throw new EndgueltigerFehler(new TwitchAnmeldeFehler("Für Flüsternachrichten ist eine Twitch-Anmeldung nötig."));

        var eingang = Channel.CreateUnbounded<Eingang>(new UnboundedChannelOptions { SingleReader = true });
        EventSubVerbindung? aktuell = null;
        EventSubVerbindung? wechsel = null;
        try
        {
            aktuell = await EventSubVerbindung.OeffnenAsync(_fabrik, TwitchEndpunkte.EventSub, eingang.Writer, _zeit, stopp).ConfigureAwait(false);
            TimeSpan? keepalive = null;
            while (true)
            {
                var eintrag = await LesenAsync(eingang.Reader, keepalive is { } k ? k + KeepaliveZuschlag : Willkommensfrist, stopp).ConfigureAwait(false);
                if (eintrag.Von != aktuell && eintrag.Von != wechsel)
                    continue;

                if (eintrag.Text is null)
                {
                    if (eintrag.Von == wechsel)
                    {
                        _logger.LogWarning(eintrag.Fehler, "Die neue EventSub-Verbindung ist vor ihrem Willkommen abgerissen.");
                        await wechsel.DisposeAsync().ConfigureAwait(false);
                        wechsel = null;
                        continue;
                    }

                    throw new IOException($"EventSub hat die Verbindung geschlossen (Code {aktuell.Schliesscode}).", eintrag.Fehler);
                }

                var nachricht = Parsen(eintrag.Text);
                if (nachricht?.Metadaten is not { } metadaten || !ErstmalsGesehen(metadaten.NachrichtId))
                    continue;

                switch (metadaten.NachrichtTyp)
                {
                    case "session_welcome" when eintrag.Von == wechsel:
                        // Die neue Verbindung trägt die Abonnements jetzt; die alte darf zu.
                        await aktuell.DisposeAsync().ConfigureAwait(false);
                        aktuell = wechsel;
                        wechsel = null;
                        keepalive = Keepalive(nachricht);
                        _logger.LogInformation("EventSub-Verbindung gewechselt.");
                        break;

                    case "session_welcome" when keepalive is null:
                        keepalive = Keepalive(nachricht);
                        await AbonnierenAsync(nutzerId, nachricht.Nutzlast?.Sitzung?.Id, stopp).ConfigureAwait(false);
                        _backoff.Zuruecksetzen();
                        ZustandSetzen(VerbindungsZustand.Verbunden);
                        ersterVersuch.TrySetResult();
                        break;

                    case "notification":
                        Benachrichtigen(nachricht, metadaten);
                        break;

                    case "session_reconnect":
                        var adresse = NeuverbindungsAdresse(nachricht)
                            ?? throw new IOException("EventSub hat eine ungültige Adresse zum Neuverbinden geschickt.");
                        _logger.LogInformation("EventSub verlangt einen Wechsel der Verbindung.");
                        if (wechsel is not null)
                            await wechsel.DisposeAsync().ConfigureAwait(false);
                        wechsel = null;
                        wechsel = await EventSubVerbindung.OeffnenAsync(_fabrik, adresse, eingang.Writer, _zeit, stopp).ConfigureAwait(false);
                        break;

                    case "revocation":
                        var grund = nachricht.Nutzlast?.Abo?.Status ?? "unbekannt";
                        throw new EndgueltigerFehler(new TwitchFehler($"Twitch hat den Empfang von Flüsternachrichten beendet ({grund}). Bitte neu anmelden."));
                }
            }
        }
        finally
        {
            if (wechsel is not null)
                await wechsel.DisposeAsync().ConfigureAwait(false);
            if (aktuell is not null)
                await aktuell.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Liest die nächste Nachricht; bleibt sie zu lange aus, gilt die Verbindung als tot.</summary>
    private async Task<Eingang> LesenAsync(ChannelReader<Eingang> leser, TimeSpan frist, CancellationToken stopp)
    {
        using var zeitlimit = new CancellationTokenSource(frist, _zeit);
        using var lesen = CancellationTokenSource.CreateLinkedTokenSource(stopp, zeitlimit.Token);
        _logger.LogTrace(Lesebereit, "Warte bis zu {Sekunden:0} s auf die nächste EventSub-Nachricht.", frist.TotalSeconds);
        try
        {
            return await leser.ReadAsync(lesen.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stopp.IsCancellationRequested)
        {
            throw new TimeoutException($"EventSub schweigt seit {frist.TotalSeconds:0} s; die Verbindung gilt als tot.");
        }
    }

    private async Task AbonnierenAsync(string nutzerId, string? sitzungsId, CancellationToken stopp)
    {
        if (string.IsNullOrEmpty(sitzungsId))
            throw new IOException("EventSub hat im Willkommen keine Sitzungs-Id geliefert.");

        try
        {
            await _helix.EventSubAbonnierenAsync(AboTyp, AboVersion, new Dictionary<string, string> { ["user_id"] = nutzerId }, sitzungsId, stopp).ConfigureAwait(false);
        }
        catch (TwitchAnmeldeFehler ex)
        {
            throw new EndgueltigerFehler(ex);
        }
        catch (HelixFehler ex) when (ex.StatusCode is >= 400 and < 500 and not 429)
        {
            // Fehlende Berechtigung, ungültige Bedingung, entfernte Version: Wiederholen hilft nicht.
            throw new EndgueltigerFehler(ex);
        }
    }

    private void Benachrichtigen(EventSubNachricht nachricht, EventSubMetadaten metadaten)
    {
        if (metadaten.AboTyp != AboTyp || nachricht.Nutzlast?.Ereignis is not { } ereignis)
            return;

        FluesterEreignisDaten? daten;
        try
        {
            daten = ereignis.Deserialize(TwitchJson.Default.FluesterEreignisDaten);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Unlesbare Flüsternachricht verworfen.");
            return;
        }

        if (string.IsNullOrEmpty(daten?.VonId) || daten.Fluestern?.Text is not { } text)
            return;

        var fluestern = new Fluesternachricht(
            daten.FluesterId ?? metadaten.NachrichtId ?? Guid.NewGuid().ToString("N"),
            new ChatNutzer(daten.VonId, daten.VonLogin ?? "", daten.VonName ?? daten.VonLogin ?? "", null),
            new ChatNutzer(daten.AnId ?? "", daten.AnLogin ?? "", daten.AnName ?? daten.AnLogin ?? "", null),
            text,
            Zeitstempel.Lesen(metadaten.Zeitstempel) ?? _zeit.GetUtcNow(),
            IstEigene: false);
        Ereignisse.Ausloesen(Empfangen, this, fluestern, _logger);
    }

    /// <summary>Merkt sich die letzten Ids; Twitch kann eine Nachricht mehrfach zustellen, auch über beide Verbindungen.</summary>
    private bool ErstmalsGesehen(string? nachrichtId)
    {
        if (string.IsNullOrEmpty(nachrichtId))
            return true;
        if (!_gesehen.Add(nachrichtId))
            return false;

        _gesehenReihenfolge.Enqueue(nachrichtId);
        if (_gesehenReihenfolge.Count > GemerkteNachrichtIds)
            _gesehen.Remove(_gesehenReihenfolge.Dequeue());
        return true;
    }

    private EventSubNachricht? Parsen(string text)
    {
        try
        {
            return JsonSerializer.Deserialize(text, TwitchJson.Default.EventSubNachricht);
        }
        catch (JsonException ex)
        {
            _logger.LogDebug(ex, "Unlesbare EventSub-Nachricht verworfen.");
            return null;
        }
    }

    private static TimeSpan Keepalive(EventSubNachricht willkommen) =>
        willkommen.Nutzlast?.Sitzung?.KeepaliveSekunden is > 0 and var sekunden
            ? TimeSpan.FromSeconds(sekunden)
            : StandardKeepalive;

    /// <summary>Die Adresse wird unverändert benutzt, aber nur als wss-Adresse bei Twitch.</summary>
    private static Uri? NeuverbindungsAdresse(EventSubNachricht nachricht) =>
        Uri.TryCreate(nachricht.Nutzlast?.Sitzung?.NeuverbindungsAdresse, UriKind.Absolute, out var adresse)
        && adresse.Scheme == "wss"
        && TwitchSeiten.IstTwitchHost(adresse.Host)
            ? adresse
            : null;

    private void ZustandSetzen(VerbindungsZustand zustand)
    {
        lock (_sperre)
        {
            if (_zustand == zustand)
                return;
            _zustand = zustand;
        }

        Ereignisse.Ausloesen(ZustandGeaendert, this, _logger);
    }

    /// <summary>Eingang einer der beiden Verbindungen; <see cref="Text"/> null heißt: Verbindung zu.</summary>
    private sealed record Eingang(EventSubVerbindung Von, string? Text, Exception? Fehler = null);

    /// <summary>Beendet die Schleife ohne Neuversuch und gibt <see cref="Fehler"/> an <see cref="StartenAsync"/> weiter.</summary>
    private sealed class EndgueltigerFehler(TwitchFehler fehler) : Exception(fehler.Message, fehler)
    {
        public TwitchFehler Fehler { get; } = fehler;
    }

    /// <summary>Eine WebSocket-Verbindung, deren Nachrichten ein eigener Leser in den gemeinsamen Eingang schreibt.</summary>
    private sealed class EventSubVerbindung : IAsyncDisposable
    {
        private static readonly TimeSpan Schliessfrist = TimeSpan.FromSeconds(2);

        private readonly IWebSocketVerbindung _socket;
        private readonly TimeProvider _zeit;
        private readonly CancellationTokenSource _abbruch = new();
        private Task _leser = Task.CompletedTask;
        private bool _verworfen;

        private EventSubVerbindung(IWebSocketVerbindung socket, TimeProvider zeit)
        {
            _socket = socket;
            _zeit = zeit;
        }

        public int? Schliesscode => _socket.Schliesscode;

        public static async Task<EventSubVerbindung> OeffnenAsync(
            IWebSocketFabrik fabrik, Uri adresse, ChannelWriter<Eingang> eingang, TimeProvider zeit, CancellationToken ct)
        {
            var verbindung = new EventSubVerbindung(fabrik.Erstellen(), zeit);
            try
            {
                using var frist = new CancellationTokenSource(Verbindungsfrist, zeit);
                using var verbinden = CancellationTokenSource.CreateLinkedTokenSource(ct, frist.Token);
                await verbindung._socket.VerbindenAsync(adresse, verbinden.Token).ConfigureAwait(false);
            }
            catch
            {
                await verbindung.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            verbindung._leser = Task.Run(() => verbindung.LesenAsync(eingang), CancellationToken.None);
            return verbindung;
        }

        /// <summary>Schließt geordnet, beendet den Leser und gibt den Socket frei; ein gescheitertes Schließen überspringt nichts.</summary>
        public async ValueTask DisposeAsync()
        {
            if (_verworfen)
                return;
            _verworfen = true;

            try
            {
                // Die App sendet über EventSub nichts außer diesem Close-Frame; ein paralleles Senden gibt es nicht.
                using var schliessen = new CancellationTokenSource(Schliessfrist, _zeit);
                await _socket.SchliessenAsync(schliessen.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Die Verbindung ist ohnehin am Ende; aufgeräumt wird trotzdem vollständig.
            }
            finally
            {
                await _abbruch.CancelAsync().ConfigureAwait(false);
                await _leser.ConfigureAwait(false);
                try
                {
                    await _socket.DisposeAsync().ConfigureAwait(false);
                }
                finally
                {
                    _abbruch.Dispose();
                }
            }
        }

        private async Task LesenAsync(ChannelWriter<Eingang> eingang)
        {
            try
            {
                while (true)
                {
                    var text = await _socket.EmpfangenAsync(_abbruch.Token).ConfigureAwait(false);
                    eingang.TryWrite(new Eingang(this, text));
                    if (text is null)
                        return;
                }
            }
            catch (OperationCanceledException) when (_abbruch.IsCancellationRequested)
            {
                // Verbindung wird geschlossen.
            }
            catch (Exception ex)
            {
                eingang.TryWrite(new Eingang(this, null, ex));
            }
        }
    }
}
