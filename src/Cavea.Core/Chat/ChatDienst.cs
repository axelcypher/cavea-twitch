using Cavea.Core.Chat.Irc;
using Cavea.Core.Einstellungen;
using Cavea.Core.Emotes;
using Cavea.Core.Gemeinsam;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Chat;

/// <summary>
/// Chat aller geöffneten Kanäle über eine gemeinsame IRC-Verbindung, mit Referenzzählung der Beitritte und dem
/// Nachbau eigener Nachrichten. Badges und Emotes verwaltet der <see cref="ChatKatalog"/>.
/// </summary>
/// <remarks>Ereignisse kommen auf dem Lesethread der Verbindung.</remarks>
internal sealed class ChatDienst : IChatDienst
{
    /// <summary>So lange wartet eine gesendete Nachricht ab dem Senden auf ihr USERSTATE, danach gilt sie als verworfen.</summary>
    internal static readonly TimeSpan EigeneNachrichtFrist = TimeSpan.FromSeconds(10);

    /// <summary>Meldung für Chat-Befehle, die Twitch über IRC nicht mehr annimmt.</summary>
    internal const string BefehlNichtUnterstuetzt =
        "Chat-Befehle wie /w oder /ban werden nicht unterstützt. Flüstern geht über die Nutzerkarte.";

    /// <summary>So viele Nachrichten je Kanal merkt sich der Dienst, um eigene Antworten mit Bezug zu zeigen.</summary>
    private const int GemerkteNachrichtenJeKanal = 300;

    private readonly ITwitchAnmeldung _anmeldung;
    private readonly IEinstellungen _einstellungen;
    private readonly TimeProvider _zeit;
    private readonly ILogger<ChatDienst> _logger;
    private readonly IrcVerbindung _irc;
    private readonly ChatKatalog _katalog;
    private readonly CancellationTokenSource _lebensdauer = new();
    private readonly Lock _sperre = new();
    private readonly Dictionary<string, KanalDaten> _nachId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KanalDaten> _nachLogin = new(StringComparer.Ordinal);

    private Task _anmeldewechsel = Task.CompletedTask;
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
        _einstellungen = einstellungen;
        _zeit = zeit;
        _logger = logger;
        _katalog = new ChatKatalog(anmeldung, helix, anbieter, zeit, logger);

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
        _katalog.Starten();

        // Liefen Kanäle schon ohne Anmeldung, fehlen Badges und eigene Emotes: sofort nachladen, nicht erst im Takt.
        var nachladen = _katalog.AusgelassenesNachladenAsync(ct);
        await _irc.StartenAsync(ct).ConfigureAwait(false);
        await nachladen.ConfigureAwait(false);
    }

    public async Task BeitretenAsync(Kanal kanal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(kanal);
        ArgumentException.ThrowIfNullOrWhiteSpace(kanal.Id);
        var login = TwitchLogin.Normalisieren(kanal.Login);

        lock (_sperre)
        {
            ObjectDisposedException.ThrowIf(_verworfen, this);
            if (!_nachId.TryGetValue(kanal.Id, out var daten))
            {
                daten = new KanalDaten(kanal with { Login = login }, _zeit);
                _nachId[kanal.Id] = daten;
                _nachLogin[login] = daten;
            }

            daten.Beitritte++;
        }

        var laden = _katalog.KanalAufnehmenAsync(kanal.Id, ct);
        await _irc.BeitretenAsync(login, ct).ConfigureAwait(false);
        await laden.ConfigureAwait(false);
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

        _katalog.KanalEntfernen(kanalId);
        await _irc.VerlassenAsync(login, ct).ConfigureAwait(false);
    }

    /// <exception cref="TwitchFehler">
    /// Ohne Verbindung, ohne Beitritt, bei zu langer Nachricht oder bei Chat-Befehlen außer „/me“.
    /// </exception>
    public async Task SendenAsync(string kanalId, string text, string? antwortAufNachrichtId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(kanalId);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (_anmeldung.Zugang is null)
            throw new TwitchAnmeldeFehler("Zum Schreiben ist eine Twitch-Anmeldung nötig.");
        if (Zustand != VerbindungsZustand.Verbunden)
            throw new TwitchFehler("Nicht mit dem Twitch-Chat verbunden.");

        var bereinigt = text.ReplaceLineEndings(" ");
        if (IstChatBefehl(bereinigt))
            throw new TwitchFehler(BefehlNichtUnterstuetzt);
        var laenge = ChatRegeln.Zeichen(bereinigt);
        if (laenge > ChatRegeln.MaxZeichen)
            throw new TwitchFehler($"Die Nachricht ist zu lang ({laenge} von höchstens {ChatRegeln.MaxZeichen} Zeichen).");

        KanalDaten? daten;
        lock (_sperre)
            daten = _nachId.GetValueOrDefault(kanalId);
        if (daten is null)
            throw new TwitchFehler("Diesem Chat ist die App nicht beigetreten.");

        var ausstehend = daten.Ausstehend.Einreihen(bereinigt, antwortAufNachrichtId);
        try
        {
            await _irc.NachrichtSendenAsync(daten.Kanal.Login, bereinigt, antwortAufNachrichtId, ct).ConfigureAwait(false);
            daten.Ausstehend.Gesendet(ausstehend);
        }
        catch
        {
            daten.Ausstehend.Entfernen(ausstehend);
            throw;
        }
    }

    public IReadOnlyCollection<Emote> EmotesFuer(string kanalId)
    {
        ArgumentNullException.ThrowIfNull(kanalId);
        return _katalog.EmotesFuer(kanalId);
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
        await _lebensdauer.CancelAsync().ConfigureAwait(false);
        await anmeldewechsel.ConfigureAwait(false);
        await _irc.DisposeAsync().ConfigureAwait(false);
        await _katalog.DisposeAsync().ConfigureAwait(false);
        _lebensdauer.Dispose();
    }

    /// <summary>
    /// Über IRC nimmt Twitch nur noch „/me“ an; andere Befehle („/w“, „.ban“ …) kämen als <c>unrecognized_cmd</c> zurück.
    /// </summary>
    internal static bool IstChatBefehl(string text) =>
        text.Length >= 2
        && text[0] is '/' or '.'
        && char.IsAsciiLetter(text[1])
        && !text.StartsWith("/me ", StringComparison.Ordinal);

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

        KanalDaten? daten;
        lock (_sperre)
        {
            if (!_nachLogin.TryGetValue(login, out daten))
                return null;
        }

        var stand = _katalog.Stand(daten.Kanal.Id);
        var kontext = new ChatKontext(
            daten.Kanal.Id, stand.KanalBadges, stand.GlobaleBadges, stand.Twitch, stand.Drittanbieter, ich, HervorhebungFuer(ich));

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
                if (IstAbweisung(nachricht.Tag("msg-id")))
                    daten.Ausstehend.AeltesteVerwerfen();
                return ChatAbbildung.Meldung(nachricht, kontext, jetzt);

            case "USERSTATE":
                return EigeneNachricht(nachricht, daten, kontext, jetzt);

            default:
                return null;
        }
    }

    /// <summary>
    /// Abgewiesene eigene Nachrichten (msg_duplicate, msg_ratelimit, msg_slowmode …, unbekannte Befehle) bekommen kein
    /// USERSTATE; ihr Eintrag muss deshalb aus der Warteschlange.
    /// </summary>
    private static bool IstAbweisung(string? msgId) =>
        msgId is not null
        && (msgId.StartsWith("msg_", StringComparison.Ordinal) || msgId == "unrecognized_cmd");

    /// <summary>USERSTATE mit <c>id</c> bestätigt die älteste ausstehende eigene Nachricht; ohne <c>id</c> kam es vom Beitritt.</summary>
    private ChatNachricht? EigeneNachricht(IrcNachricht userState, KanalDaten daten, ChatKontext kontext, DateTimeOffset jetzt)
    {
        if (userState.TagMitWert("id") is null || kontext.Ich is null || daten.Ausstehend.Bestaetigen() is not { } gesendet)
            return null;

        Antwortbezug? antwort = null;
        if (gesendet.AntwortAuf is { } elternId)
        {
            lock (_sperre)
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

        var bezug = new Antwortbezug(nachricht.Id, nachricht.Absender.Login, nachricht.Absender.Anzeigename, nachricht.Rohtext);
        lock (_sperre)
        {
            if (!daten.Gemerkt.TryAdd(nachricht.Id, bezug))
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
            var ct = _lebensdauer.Token;
            _anmeldewechsel = _anmeldewechsel
                .ContinueWith(_ => NachAnmeldewechselAsync(ct), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default)
                .Unwrap();
        }
    }

    /// <summary>
    /// Stoppt und verbindet neu, wenn nach dem Stoppen ein Nutzer verbunden sein soll. Maßgeblich ist dieser Stand und
    /// nicht der beim Wechsel: Ein <see cref="VerbindenAsync"/>, das dem Stoppen zuvorkam, geht so nicht verloren.
    /// </summary>
    /// <remarks>Wirft nie; Fehler landen im Protokoll.</remarks>
    private async Task NachAnmeldewechselAsync(CancellationToken ct)
    {
        try
        {
            await _irc.StoppenAsync().ConfigureAwait(false);
            bool neuVerbinden;
            lock (_sperre)
                neuVerbinden = _verbundenAls is not null;
            if (!neuVerbinden)
            {
                _logger.LogInformation("Von Twitch abgemeldet; der Chat ist getrennt.");
                return;
            }

            // Die eigenen Twitch-Emotes hängen am Nutzer und werden deshalb neu geladen.
            _logger.LogInformation("Twitch-Anmeldung gewechselt; der Chat verbindet sich neu.");
            await _irc.StartenAsync(ct).ConfigureAwait(false);
            await _katalog.AlleKanaeleNeuLadenAsync(ct).ConfigureAwait(false);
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

    private sealed record HervorhebungsStand(EigenerNutzer? Ich, IReadOnlyList<string> Woerter, Hervorhebung Hervorhebung);

    /// <summary>Chat-Zustand eines beigetretenen Kanals; Zugriff nur unter <see cref="_sperre"/> (außer <see cref="Ausstehend"/>).</summary>
    private sealed class KanalDaten(Kanal kanal, TimeProvider zeit)
    {
        public Kanal Kanal { get; } = kanal;

        public int Beitritte { get; set; }

        public RaumStatus? Raum { get; set; }

        /// <summary>Threadsicher für sich.</summary>
        public AusstehendeNachrichten Ausstehend { get; } = new(EigeneNachrichtFrist, zeit);

        public Dictionary<string, Antwortbezug> Gemerkt { get; } = new(StringComparer.Ordinal);

        public Queue<string> GemerktReihenfolge { get; } = new();
    }
}
