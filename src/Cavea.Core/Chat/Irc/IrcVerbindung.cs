using System.Net.WebSockets;
using Cavea.Core.Gemeinsam;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Chat.Irc;

/// <summary>
/// Eine IRC-Verbindung zu Twitch über WebSocket: Anmeldung, PING/PONG, Neuaufbau mit wachsendem Abstand,
/// Erkennung toter Verbindungen, Wiederbeitritt und Senderaten.
/// </summary>
/// <remarks>
/// <see cref="NachrichtEmpfangen"/> kommt auf dem Lesethread der Verbindung; Empfänger müssen schnell zurückkehren.
/// Jeder Verbindungsaufbau holt ein frisches Token über <see cref="ITwitchAnmeldung.GueltigesTokenAsync"/>.
/// Starten und Stoppen laufen nacheinander: Ein Start wartet, bis eine laufende Beendigung abgeschlossen ist.
/// </remarks>
internal sealed class IrcVerbindung : IAsyncDisposable
{
    /// <summary>Ohne jeden Verkehr so lange gilt die Verbindung als tot (Twitch pingt etwa alle fünf Minuten).</summary>
    internal static readonly TimeSpan Totzeit = TimeSpan.FromMinutes(6);

    /// <summary>Nach so langer Stille fragt die App selbst per PING nach.</summary>
    internal static readonly TimeSpan PingNachStille = TimeSpan.FromMinutes(4);

    internal static readonly TimeSpan Waechterintervall = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan Verbindungsfrist = TimeSpan.FromSeconds(20);
    internal static readonly TimeSpan BackoffBasis = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan BackoffMaximum = TimeSpan.FromMinutes(2);

    /// <summary>So lange darf das geordnete Schließen auf ein laufendes Senden warten.</summary>
    internal static readonly TimeSpan Schliessfrist = TimeSpan.FromSeconds(2);

    private readonly ITwitchAnmeldung _anmeldung;
    private readonly IWebSocketFabrik _fabrik;
    private readonly TimeProvider _zeit;
    private readonly ILogger _logger;
    private readonly Backoff _backoff;

    // Senderaten für normale Konten laut dev.twitch.tv/docs/chat (Abschnitt „Rate Limits“).
    private readonly Ratenbegrenzer _nachrichten;
    private readonly Ratenbegrenzer _beitritte;
    private readonly Dictionary<string, Ratenbegrenzer> _nachrichtenJeKanal = new(StringComparer.Ordinal);

    /// <summary>Senden und Schließen nacheinander; ClientWebSocket erlaubt immer nur einen Sendevorgang.</summary>
    private readonly SemaphoreSlim _sendeSperre = new(1, 1);

    /// <summary>Starten und Stoppen nacheinander, damit sich alte und neue Sitzung nie überlappen.</summary>
    private readonly SemaphoreSlim _steuerSperre = new(1, 1);

    private readonly Lock _sperre = new();
    private readonly HashSet<string> _kanaele = new(StringComparer.Ordinal);

    private VerbindungsZustand _zustand = VerbindungsZustand.Getrennt;
    private IWebSocketVerbindung? _angemeldet;
    private CancellationTokenSource? _stopp;
    private Task _schleife = Task.CompletedTask;
    private TaskCompletionSource _ersterVersuch = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Monotoner Zeitstempel (<see cref="TimeProvider.GetTimestamp"/>) des letzten Verkehrs.</summary>
    private long _letzterVerkehr;
    private bool _verworfen;

    public IrcVerbindung(ITwitchAnmeldung anmeldung, IWebSocketFabrik fabrik, TimeProvider zeit, ILogger logger, Random? zufall = null)
    {
        _anmeldung = anmeldung;
        _fabrik = fabrik;
        _zeit = zeit;
        _logger = logger;
        _backoff = new Backoff(BackoffBasis, BackoffMaximum, zufall);
        _nachrichten = new Ratenbegrenzer(20, TimeSpan.FromSeconds(30), zeit);
        _beitritte = new Ratenbegrenzer(20, TimeSpan.FromSeconds(10), zeit);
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

    public event EventHandler<IrcNachricht>? NachrichtEmpfangen;

    /// <summary>Twitch hat die Anmeldung endgültig abgelehnt; die Verbindung bleibt getrennt.</summary>
    public event EventHandler<TwitchFehler>? AnmeldungGescheitert;

    /// <summary>
    /// Startet die Verbindung (falls nicht schon aktiv) und wartet auf den ersten Versuch. Scheitert er am Netz,
    /// kehrt die Methode trotzdem zurück; der Neuaufbau läuft im Hintergrund weiter.
    /// </summary>
    /// <exception cref="TwitchAnmeldeFehler">Wenn kein Zugang besteht oder Twitch die Anmeldung ablehnt.</exception>
    public async Task StartenAsync(CancellationToken ct)
    {
        TaskCompletionSource ersterVersuch;
        var gestartet = false;
        await _steuerSperre.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (_sperre)
            {
                ObjectDisposedException.ThrowIf(_verworfen, this);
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

    /// <summary>Beendet die Verbindung und wartet, bis die Sitzung zu ist; beigetretene Kanäle bleiben vorgemerkt.</summary>
    public async Task StoppenAsync()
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

    /// <summary>Merkt den Kanal vor und tritt bei, sobald (bzw. falls schon) eine Verbindung besteht.</summary>
    /// <exception cref="ArgumentException">Wenn <paramref name="login"/> kein gültiger Twitch-Login ist.</exception>
    public async Task BeitretenAsync(string login, CancellationToken ct)
    {
        login = TwitchLogin.Normalisieren(login);
        IWebSocketVerbindung? socket;
        lock (_sperre)
        {
            if (!_kanaele.Add(login))
                return;
            socket = _angemeldet;
        }

        if (socket is null)
            return;

        await _beitritte.WartenAsync(ct).ConfigureAwait(false);
        if (KanalVorgemerkt(login))
            await SendenOhneFehlerAsync(socket, $"JOIN #{login}", ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Verlässt den Kanal und vergisst ihn für künftige Neuaufbauten. Sendungen, die noch an der Senderate des Kanals
    /// warten, enden mit <see cref="TwitchFehler"/>.
    /// </summary>
    /// <exception cref="ArgumentException">Wenn <paramref name="login"/> kein gültiger Twitch-Login ist.</exception>
    public async Task VerlassenAsync(string login, CancellationToken ct)
    {
        login = TwitchLogin.Normalisieren(login);
        IWebSocketVerbindung? socket;
        Ratenbegrenzer? jeKanal;
        lock (_sperre)
        {
            if (!_kanaele.Remove(login))
                return;
            socket = _angemeldet;
            _nachrichtenJeKanal.Remove(login, out jeKanal);
        }

        jeKanal?.Dispose();
        if (socket is not null)
            await SendenOhneFehlerAsync(socket, $"PART #{login}", ct).ConfigureAwait(false);
    }

    /// <summary>Sendet eine Chatnachricht in einen beigetretenen Kanal unter Einhaltung der Senderaten.</summary>
    /// <param name="antwortAuf">Id der Nachricht, auf die geantwortet wird, oder null.</param>
    /// <exception cref="TwitchFehler">
    /// Ohne Verbindung, ohne Beitritt, wenn das Senden scheitert oder der Kanal verlassen wird, während die Nachricht
    /// an der Senderate wartet.
    /// </exception>
    public async Task NachrichtSendenAsync(string login, string text, string? antwortAuf, CancellationToken ct)
    {
        login = TwitchLogin.Normalisieren(login);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        // Zeilenumbrüche würden weitere IRC-Befehle einschleusen.
        var sicher = text.ReplaceLineEndings(" ");
        var zeile = string.IsNullOrEmpty(antwortAuf)
            ? $"PRIVMSG #{login} :{sicher}"
            : $"@reply-parent-msg-id={IrcNachricht.TagWertVerschluesseln(antwortAuf)} PRIVMSG #{login} :{sicher}";

        if (AngemeldeterSocket() is null)
            throw NichtVerbunden();

        Ratenbegrenzer jeKanal;
        lock (_sperre)
        {
            ObjectDisposedException.ThrowIf(_verworfen, this);
            if (!_kanaele.Contains(login))
                throw new TwitchFehler("Diesem Chat ist die Verbindung nicht beigetreten.");

            // Begrenzer gibt es nur für beigetretene Kanäle; VerlassenAsync entfernt und verwirft ihn wieder.
            if (!_nachrichtenJeKanal.TryGetValue(login, out jeKanal!))
            {
                // Ohne Moderations- oder VIP-Rechte höchstens eine Nachricht je Sekunde und Kanal.
                jeKanal = new Ratenbegrenzer(1, TimeSpan.FromSeconds(1), _zeit);
                _nachrichtenJeKanal[login] = jeKanal;
            }
        }

        try
        {
            await _nachrichten.WartenAsync(ct).ConfigureAwait(false);
            await jeKanal.WartenAsync(ct).ConfigureAwait(false);
        }
        catch (ObjectDisposedException ex)
        {
            throw new TwitchFehler("Die Nachricht wurde nicht gesendet, weil der Chat verlassen oder getrennt wurde.", ex);
        }

        var socket = AngemeldeterSocket() ?? throw NichtVerbunden();
        try
        {
            await SendenAsync(socket, zeile, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            throw new TwitchFehler("Die Nachricht konnte nicht gesendet werden; die Chatverbindung ist unterbrochen.", ex);
        }
    }

    public async ValueTask DisposeAsync()
    {
        List<Ratenbegrenzer> begrenzer;
        lock (_sperre)
        {
            if (_verworfen)
                return;
            _verworfen = true;
        }

        await StoppenAsync().ConfigureAwait(false);

        lock (_sperre)
            begrenzer = [_nachrichten, _beitritte, .. _nachrichtenJeKanal.Values];
        foreach (var eintrag in begrenzer)
            eintrag.Dispose();
    }

    private async Task SchleifeAsync(TaskCompletionSource ersterVersuch, CancellationToken stopp)
    {
        var abgelehnteAnmeldungen = 0;
        try
        {
            while (!stopp.IsCancellationRequested)
            {
                SitzungsEnde ende;
                string? abgelehntesToken = null;
                try
                {
                    (ende, abgelehntesToken) = await SitzungAsync(ersterVersuch, stopp).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stopp.IsCancellationRequested)
                {
                    break;
                }
                catch (TwitchAnmeldeFehler ex)
                {
                    Scheitern(ersterVersuch, ex);
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Die Chatverbindung zu Twitch ist abgerissen.");
                    ende = SitzungsEnde.Verloren;
                }

                if (ende == SitzungsEnde.Angemeldet)
                    abgelehnteAnmeldungen = 0;

                if (ende == SitzungsEnde.AnmeldungAbgelehnt)
                {
                    // Einmal mit erneuertem Token versuchen; lehnt Twitch erneut ab, ist der Zugang nicht nutzbar.
                    if (++abgelehnteAnmeldungen > 1)
                    {
                        Scheitern(ersterVersuch, new TwitchAnmeldeFehler("Twitch hat die Chat-Anmeldung abgelehnt. Bitte neu anmelden."));
                        break;
                    }

                    try
                    {
                        await _anmeldung.ErneuernNachAblehnungAsync(abgelehntesToken!, stopp).ConfigureAwait(false);
                        ZustandSetzen(VerbindungsZustand.WiederVerbinden);
                        continue;
                    }
                    catch (TwitchAnmeldeFehler ex)
                    {
                        Scheitern(ersterVersuch, ex);
                        break;
                    }
                    catch (TwitchFehler ex)
                    {
                        // Twitch nicht erreichbar: Das zählt nicht als zweite Ablehnung, nach dem Abstand neu versuchen.
                        abgelehnteAnmeldungen--;
                        _logger.LogWarning(ex, "Das Token für den Chat konnte nicht erneuert werden.");
                    }
                }

                ZustandSetzen(VerbindungsZustand.WiederVerbinden);
                ersterVersuch.TrySetResult();

                if (ende == SitzungsEnde.Serverwechsel)
                    continue;

                var wartezeit = _backoff.Naechster();
                _logger.LogInformation("Neuer Verbindungsversuch zum Chat in {Sekunden:0.0} s.", wartezeit.TotalSeconds);
                await Task.Delay(wartezeit, _zeit, stopp).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stopp.IsCancellationRequested)
        {
            // Gestoppt.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Die Chatverbindung ist unerwartet ausgefallen.");
        }
        finally
        {
            ersterVersuch.TrySetResult();
            ZustandSetzen(VerbindungsZustand.Getrennt);
        }
    }

    private void Scheitern(TaskCompletionSource ersterVersuch, TwitchAnmeldeFehler fehler)
    {
        _logger.LogWarning("Chat-Anmeldung gescheitert: {Meldung}", fehler.Message);
        ersterVersuch.TrySetException(fehler);
        Ereignisse.Ausloesen(AnmeldungGescheitert, this, (TwitchFehler)fehler, _logger);
    }

    /// <summary>Eine Verbindung von Aufbau bis Abriss.</summary>
    private async Task<(SitzungsEnde Ende, string? Token)> SitzungAsync(TaskCompletionSource ersterVersuch, CancellationToken stopp)
    {
        var token = await _anmeldung.GueltigesTokenAsync(stopp).ConfigureAwait(false);
        var login = _anmeldung.Zugang?.Login ?? throw new TwitchAnmeldeFehler("Nicht bei Twitch angemeldet.");

        var socket = _fabrik.Erstellen();
        using var sitzung = CancellationTokenSource.CreateLinkedTokenSource(stopp);
        var waechter = Task.CompletedTask;
        var beitritte = Task.CompletedTask;
        var angemeldet = false;
        try
        {
            using (var frist = new CancellationTokenSource(Verbindungsfrist, _zeit))
            using (var verbinden = CancellationTokenSource.CreateLinkedTokenSource(stopp, frist.Token))
            {
                await socket.VerbindenAsync(TwitchEndpunkte.Irc, verbinden.Token).ConfigureAwait(false);
            }

            VerkehrMerken();
            await SendenAsync(socket, "CAP REQ :twitch.tv/tags twitch.tv/commands", sitzung.Token).ConfigureAwait(false);
            await SendenAsync(socket, $"PASS oauth:{token}", sitzung.Token).ConfigureAwait(false);
            await SendenAsync(socket, $"NICK {login}", sitzung.Token).ConfigureAwait(false);
            waechter = WaechterAsync(socket, sitzung);

            while (true)
            {
                var text = await socket.EmpfangenAsync(sitzung.Token).ConfigureAwait(false);
                if (text is null)
                {
                    _logger.LogInformation("Twitch hat die Chatverbindung geschlossen (Code {Code}).", socket.Schliesscode);
                    return (angemeldet ? SitzungsEnde.Angemeldet : SitzungsEnde.Verloren, null);
                }

                VerkehrMerken();
                foreach (var zeile in IrcZeilen.Teilen(text))
                {
                    var nachricht = IrcNachricht.Parsen(zeile);
                    if (nachricht is null)
                    {
                        _logger.LogDebug("Unlesbare IRC-Zeile verworfen.");
                        continue;
                    }

                    switch (nachricht.Kommando)
                    {
                        case "PING":
                            var antwort = nachricht.Parameter.Count > 0 ? nachricht.Parameter[^1] : "tmi.twitch.tv";
                            await SendenAsync(socket, $"PONG :{antwort}", sitzung.Token).ConfigureAwait(false);
                            break;

                        case "PONG":
                            break;

                        case "RECONNECT":
                            _logger.LogInformation("Twitch verlangt einen Neuaufbau der Chatverbindung.");
                            return (SitzungsEnde.Serverwechsel, null);

                        case "001":
                            angemeldet = true;
                            beitritte = AngemeldetAsync(socket, ersterVersuch, sitzung.Token);
                            break;

                        case "NOTICE" when nachricht.Kanal is null && IstAnmeldefehler(nachricht.Text):
                            _logger.LogWarning("Twitch lehnt die Chat-Anmeldung ab: {Meldung}", nachricht.Text);
                            return (SitzungsEnde.AnmeldungAbgelehnt, token);

                        default:
                            Ereignisse.Ausloesen(NachrichtEmpfangen, this, nachricht, _logger);
                            break;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (!stopp.IsCancellationRequested && sitzung.IsCancellationRequested)
        {
            // Der Wächter hat die Sitzung wegen Stille abgebrochen.
            return (angemeldet ? SitzungsEnde.Angemeldet : SitzungsEnde.Verloren, null);
        }
        finally
        {
            lock (_sperre)
            {
                if (_angemeldet == socket)
                    _angemeldet = null;
            }

            await sitzung.CancelAsync().ConfigureAwait(false);
            await waechter.ConfigureAwait(false);
            await beitritte.ConfigureAwait(false);
            await SchliessenAsync(socket).ConfigureAwait(false);
            await socket.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Nach „001“: als verbunden melden und allen vorgemerkten Kanälen (wieder) beitreten.</summary>
    private Task AngemeldetAsync(IWebSocketVerbindung socket, TaskCompletionSource ersterVersuch, CancellationToken ct)
    {
        string[] kanaele;
        lock (_sperre)
        {
            // Erst den Socket freigeben, dann die Liste lesen: BeitretenAsync tritt so entweder selbst bei oder steht in der Liste.
            _angemeldet = socket;
            kanaele = [.. _kanaele];
        }

        _backoff.Zuruecksetzen();
        ZustandSetzen(VerbindungsZustand.Verbunden);
        ersterVersuch.TrySetResult();
        _logger.LogInformation("Mit dem Twitch-Chat verbunden; trete {Anzahl} Kanälen bei.", kanaele.Length);
        return AllenBeitretenAsync(socket, kanaele, ct);
    }

    private async Task AllenBeitretenAsync(IWebSocketVerbindung socket, string[] kanaele, CancellationToken ct)
    {
        try
        {
            foreach (var login in kanaele)
            {
                await _beitritte.WartenAsync(ct).ConfigureAwait(false);
                if (KanalVorgemerkt(login))
                    await SendenAsync(socket, $"JOIN #{login}", ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Sitzung beendet; der nächste Aufbau tritt erneut bei.
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Wiederbeitritt abgebrochen; die Verbindung ist weg.");
        }
    }

    /// <summary>Bricht die Sitzung ab, wenn zu lange nichts ankommt; fragt vorher einmal per PING nach.</summary>
    private async Task WaechterAsync(IWebSocketVerbindung socket, CancellationTokenSource sitzung)
    {
        var gepingt = false;
        try
        {
            while (true)
            {
                await Task.Delay(Waechterintervall, _zeit, sitzung.Token).ConfigureAwait(false);
                var stille = _zeit.GetElapsedTime(Interlocked.Read(ref _letzterVerkehr));
                if (stille >= Totzeit)
                {
                    _logger.LogWarning("Seit {Minuten:0} Minuten kein Verkehr im Chat; die Verbindung wird neu aufgebaut.", stille.TotalMinutes);
                    await sitzung.CancelAsync().ConfigureAwait(false);
                    return;
                }

                if (stille < PingNachStille)
                {
                    gepingt = false;
                }
                else if (!gepingt)
                {
                    gepingt = true;
                    await SendenAsync(socket, "PING :tmi.twitch.tv", sitzung.Token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Sitzung beendet.
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Der Verbindungswächter wurde beendet.");
        }
    }

    private async Task SendenAsync(IWebSocketVerbindung socket, string zeile, CancellationToken ct)
    {
        await _sendeSperre.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await socket.SendenAsync(zeile, ct).ConfigureAwait(false);
        }
        finally
        {
            _sendeSperre.Release();
        }
    }

    /// <summary>
    /// Schließen sendet einen Close-Frame und gehört deshalb unter die Sendesperre. Hängt ein Senden länger als die
    /// Schließfrist, wird ohne Close-Frame verworfen.
    /// </summary>
    private async Task SchliessenAsync(IWebSocketVerbindung socket)
    {
        using var frist = new CancellationTokenSource(Schliessfrist, _zeit);
        try
        {
            await _sendeSperre.WaitAsync(frist.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _logger.LogDebug("Chatverbindung ohne Close-Frame verworfen, weil noch ein Senden hing.");
            return;
        }

        try
        {
            await socket.SchliessenAsync(frist.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Die Chatverbindung ließ sich nicht geordnet schließen.");
        }
        finally
        {
            _sendeSperre.Release();
        }
    }

    /// <summary>Für JOIN/PART: Scheitert das Senden, ist die Verbindung weg und der Neuaufbau holt es nach.</summary>
    private async Task SendenOhneFehlerAsync(IWebSocketVerbindung socket, string zeile, CancellationToken ct)
    {
        try
        {
            await SendenAsync(socket, zeile, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "IRC-Befehl konnte nicht gesendet werden; der Neuaufbau holt ihn nach.");
        }
    }

    private bool KanalVorgemerkt(string login)
    {
        lock (_sperre)
            return _kanaele.Contains(login);
    }

    private IWebSocketVerbindung? AngemeldeterSocket()
    {
        lock (_sperre)
            return _angemeldet;
    }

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

    /// <remarks>Monotone Zeit: Ein Sprung der Systemuhr täuscht weder Stille vor noch verdeckt er sie.</remarks>
    private void VerkehrMerken() => Interlocked.Exchange(ref _letzterVerkehr, _zeit.GetTimestamp());

    private static bool IstAnmeldefehler(string? text) =>
        text is not null
        && (text.Contains("Login authentication failed", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Improperly formatted auth", StringComparison.OrdinalIgnoreCase));

    private static TwitchFehler NichtVerbunden() => new("Nicht mit dem Twitch-Chat verbunden.");

    private enum SitzungsEnde
    {
        /// <summary>Verbindung weg, bevor Twitch die Anmeldung bestätigt hat.</summary>
        Verloren,

        /// <summary>Verbindung weg, nachdem sie angemeldet war.</summary>
        Angemeldet,

        /// <summary>Twitch hat RECONNECT geschickt: sofort neu verbinden.</summary>
        Serverwechsel,

        AnmeldungAbgelehnt,
    }
}

/// <summary>Teilt eine WebSocket-Nachricht in IRC-Zeilen.</summary>
internal static class IrcZeilen
{
    /// <remarks>
    /// Twitch schickt je WebSocket-Nachricht eine oder mehrere vollständige Zeilen, getrennt durch CRLF; die letzte
    /// Zeile kann ohne CRLF enden. Leere Zeilen fallen weg.
    /// </remarks>
    public static IEnumerable<string> Teilen(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var zeile in text.Split('\n'))
        {
            var ohneCr = zeile.TrimEnd('\r');
            if (ohneCr.Length > 0)
                yield return ohneCr;
        }
    }
}
