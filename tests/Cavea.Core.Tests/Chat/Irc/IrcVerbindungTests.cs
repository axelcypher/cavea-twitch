using Cavea.Core.Chat;
using Cavea.Core.Chat.Irc;
using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Chat.Irc;

public sealed class IrcVerbindungTests : IAsyncDisposable
{
    private const string Willkommen = ":tmi.twitch.tv 001 ich :Welcome, GLHF!\r\n";

    /// <summary>Der erste Abstand nach einer erfolgreichen Verbindung ist höchstens <see cref="IrcVerbindung.BackoffBasis"/>.</summary>
    private static readonly Func<TimeSpan, bool> ErsterBackoff = rest => rest > TimeSpan.Zero && rest <= IrcVerbindung.BackoffBasis;

    private readonly TestUhr _zeit = new();
    private readonly FalscheWebSocketFabrik _fabrik = new();
    private readonly ITwitchAnmeldung _anmeldung = TestWerte.Anmeldung();
    private readonly IrcVerbindung _irc;
    private readonly List<IrcNachricht> _empfangen = [];
    private readonly Zustandsverlauf _zustand;

    public IrcVerbindungTests()
    {
        _irc = new IrcVerbindung(_anmeldung, _fabrik, _zeit, NullLogger.Instance);
        _irc.NachrichtEmpfangen += (_, n) =>
        {
            lock (_empfangen)
                _empfangen.Add(n);
        };
        _zustand = new Zustandsverlauf(() => _irc.Zustand);
        _irc.ZustandGeaendert += _zustand.Geaendert;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _irc.DisposeAsync();

    [Fact]
    public async Task Meldet_sich_mit_Tags_Commands_Token_und_Login_an()
    {
        var socket = await VerbindenAsync();

        Assert.Equal(TwitchEndpunkte.Irc, socket.Adresse);
        Assert.Equal(["CAP REQ :twitch.tv/tags twitch.tv/commands", "PASS oauth:zugriff-1", "NICK ich"], socket.Gesendet);
        Assert.Equal(VerbindungsZustand.Verbunden, _irc.Zustand);
        Assert.Equal([VerbindungsZustand.Verbindet, VerbindungsZustand.Verbunden], Zustaende());
    }

    [Fact]
    public async Task Ping_wird_mit_Pong_beantwortet()
    {
        var socket = await VerbindenAsync();

        await socket.EmpfangeUndWarteAsync("PING :tmi.twitch.tv\r\n");

        Assert.Equal("PONG :tmi.twitch.tv", socket.Gesendet[^1]);
        Assert.Empty(Empfangen());
    }

    [Fact]
    public async Task Nachrichten_werden_einzeln_weitergereicht()
    {
        var socket = await VerbindenAsync();

        await socket.EmpfangeUndWarteAsync("@room-id=1 :tmi.twitch.tv ROOMSTATE #a\r\n:x!x@x.tmi.twitch.tv PRIVMSG #a :hallo\r\n");

        Assert.Equal(["ROOMSTATE", "PRIVMSG"], Empfangen().Select(n => n.Kommando));
    }

    [Fact]
    public async Task Vorgemerkte_Kanaele_werden_nach_der_Anmeldung_betreten()
    {
        await _irc.BeitretenAsync("eins", Ct);
        await _irc.BeitretenAsync("Eins", Ct);
        await _irc.BeitretenAsync("zwei", Ct);

        var socket = await VerbindenAsync();

        Assert.Equal(["JOIN #eins", "JOIN #zwei"], socket.Gesendet.Skip(3));
    }

    [Fact]
    public async Task Beitreten_und_Verlassen_im_verbundenen_Zustand()
    {
        var socket = await VerbindenAsync();

        await _irc.BeitretenAsync("drei", Ct);
        await _irc.VerlassenAsync("DREI", Ct);
        await _irc.VerlassenAsync("nie_beigetreten", Ct);

        Assert.Equal(["JOIN #drei", "PART #drei"], socket.Gesendet.Skip(3));
    }

    [Theory]
    [InlineData("#kanal")]
    [InlineData("")]
    [InlineData("papa platte")]
    [InlineData("viel_zu_lang_fuer_einen_twitch_login")]
    public async Task Ungueltige_Logins_werden_abgewiesen(string login) =>
        await Assert.ThrowsAsync<ArgumentException>(() => _irc.BeitretenAsync(login, Ct));

    [Fact]
    public async Task Reconnect_baut_mit_frischem_Token_neu_auf_und_tritt_wieder_bei()
    {
        await _irc.BeitretenAsync("eins", Ct);
        var erster = await VerbindenAsync();
        _anmeldung.GueltigesTokenAsync(Arg.Any<CancellationToken>()).Returns("zugriff-2");

        erster.Empfange(":tmi.twitch.tv RECONNECT\r\n");

        var zweiter = await AngemeldetAsync(2);
        Assert.True(erster.Verworfen);
        Assert.Contains("PASS oauth:zugriff-2", zweiter.Gesendet);
        Assert.Equal(VerbindungsZustand.WiederVerbinden, _irc.Zustand);

        await zweiter.EmpfangeUndWarteAsync(Willkommen);
        Assert.Contains("JOIN #eins", zweiter.Gesendet);
        Assert.Equal(VerbindungsZustand.Verbunden, _irc.Zustand);
    }

    [Fact]
    public async Task Verbindungsabriss_fuehrt_nach_Backoff_zum_Neuaufbau()
    {
        await _irc.BeitretenAsync("eins", Ct);
        var erster = await VerbindenAsync();

        erster.Abbrechen();

        await _zeit.VorstellenZuTimerAsync(ErsterBackoff, "Backoff nach dem Abriss");
        var zweiter = await AngemeldetAsync(2);
        Assert.Equal(VerbindungsZustand.WiederVerbinden, _irc.Zustand);
        await zweiter.EmpfangeUndWarteAsync(Willkommen);
        Assert.Contains("JOIN #eins", zweiter.Gesendet);
    }

    [Fact]
    public async Task Scheiternder_Aufbau_wird_mit_wachsendem_Abstand_wiederholt()
    {
        _fabrik.Vorbereiten(new FalscherWebSocket { VerbindenFehler = new IOException("kein Netz") });
        _fabrik.Vorbereiten(new FalscherWebSocket { VerbindenFehler = new IOException("kein Netz") });

        // Der erste gescheiterte Versuch beendet das Warten, der Neuaufbau läuft weiter.
        await _irc.StartenAsync(Ct);
        Assert.Equal(VerbindungsZustand.WiederVerbinden, _irc.Zustand);

        var erster = await _zeit.TimerAsync(rest => rest > TimeSpan.Zero, "erster Backoff");
        _zeit.Advance(erster);
        var zweiter = await _zeit.TimerAsync(rest => rest > TimeSpan.Zero, "zweiter Backoff");
        Assert.InRange(zweiter, IrcVerbindung.BackoffBasis, IrcVerbindung.BackoffBasis * 2);
        _zeit.Advance(zweiter);

        var dritter = await AngemeldetAsync(3);
        await dritter.EmpfangeUndWarteAsync(Willkommen);
        Assert.Equal(VerbindungsZustand.Verbunden, _irc.Zustand);
    }

    [Fact]
    public async Task Abgelehnte_Anmeldung_wird_mit_erneuertem_Token_wiederholt()
    {
        var start = _irc.StartenAsync(Ct);
        var erster = await AngemeldetAsync(1);
        _anmeldung.GueltigesTokenAsync(Arg.Any<CancellationToken>()).Returns("neu-zugriff-1");

        erster.Empfange(":tmi.twitch.tv NOTICE * :Login authentication failed\r\n");

        var zweiter = await AngemeldetAsync(2);
        await _anmeldung.Received(1).ErneuernNachAblehnungAsync("zugriff-1", Arg.Any<CancellationToken>());
        Assert.Contains("PASS oauth:neu-zugriff-1", zweiter.Gesendet);
        zweiter.Empfange(Willkommen);
        await start;
        Assert.Equal(VerbindungsZustand.Verbunden, _irc.Zustand);
    }

    [Fact]
    public async Task Zweimal_abgelehnte_Anmeldung_trennt_endgueltig()
    {
        TwitchFehler? gemeldet = null;
        _irc.AnmeldungGescheitert += (_, fehler) => gemeldet = fehler;
        var start = _irc.StartenAsync(Ct);

        (await AngemeldetAsync(1)).Empfange(":tmi.twitch.tv NOTICE * :Login authentication failed\r\n");
        (await AngemeldetAsync(2)).Empfange(":tmi.twitch.tv NOTICE * :Improperly formatted auth\r\n");

        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => start);
        await _zustand.BisAsync(VerbindungsZustand.Getrennt);
        Assert.NotNull(gemeldet);

        // Die Schleife ist beendet: Kein Timer steht mehr aus, also kann kein weiterer Versuch kommen.
        Assert.Empty(_zeit.Restzeiten);
        Assert.Equal(2, _fabrik.Anzahl);
    }

    [Fact]
    public async Task Ohne_Anmeldung_keine_Verbindung()
    {
        _anmeldung.GueltigesTokenAsync(Arg.Any<CancellationToken>()).Returns<string>(_ => throw new TwitchAnmeldeFehler("Nicht angemeldet."));

        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => _irc.StartenAsync(Ct));
        Assert.Equal(0, _fabrik.Anzahl);
        await _zustand.BisAsync(VerbindungsZustand.Getrennt);
    }

    [Fact]
    public async Task Stille_fuehrt_erst_zum_Ping_und_dann_zum_Neuaufbau()
    {
        var socket = await VerbindenAsync();

        // Der Wächter prüft alle 15 s; nach 4 Minuten Stille fragt er per PING nach.
        var schritte = (int)(IrcVerbindung.PingNachStille / IrcVerbindung.Waechterintervall);
        for (var i = 0; i < schritte; i++)
            await WaechterAblaufenLassenAsync();
        await socket.GesendetAsync(z => z == "PING :tmi.twitch.tv", "PING nach Stille");
        Assert.Equal(TestWerte.Start + IrcVerbindung.PingNachStille, _zeit.GetUtcNow());
        Assert.Equal(1, _fabrik.Anzahl);

        // Nach 6 Minuten gilt die Verbindung als tot.
        var weitere = (int)((IrcVerbindung.Totzeit - IrcVerbindung.PingNachStille) / IrcVerbindung.Waechterintervall);
        for (var i = 0; i < weitere; i++)
            await WaechterAblaufenLassenAsync();
        await _zeit.VorstellenZuTimerAsync(ErsterBackoff, "Backoff nach toter Verbindung");
        await AngemeldetAsync(2);
        Assert.Single(socket.Gesendet, z => z == "PING :tmi.twitch.tv");
    }

    [Fact]
    public async Task Verkehr_haelt_die_Verbindung_am_Leben()
    {
        var socket = await VerbindenAsync();

        for (var i = 0; i < 40; i++)
        {
            await WaechterAblaufenLassenAsync();
            await socket.EmpfangeUndWarteAsync(":x!x@x.tmi.twitch.tv PRIVMSG #a :noch da\r\n");
        }

        // Nach dem letzten Ablauf hat der Wächter neu gestellt, also fertig geprüft.
        await _zeit.TimerAsync(rest => rest == IrcVerbindung.Waechterintervall, "Wächter gestellt");
        Assert.Equal(40, Empfangen().Count);
        Assert.Equal(1, _fabrik.Anzahl);
        Assert.DoesNotContain("PING :tmi.twitch.tv", socket.Gesendet);
    }

    [Fact]
    public async Task Nachricht_senden_mit_Antwort_Tag_und_ohne_Zeilenumbrueche()
    {
        var socket = await VerbundenUndBeigetretenAsync("kanal", "anderer");

        await _irc.NachrichtSendenAsync("kanal", "hallo\r\nPRIVMSG #anderer :böse", null, Ct);
        await _irc.NachrichtSendenAsync("anderer", "gut", "885196de-cb67-427a-baa8-82f9b0fcd05f", Ct);

        Assert.Equal(
            ["PRIVMSG #kanal :hallo PRIVMSG #anderer :böse", "@reply-parent-msg-id=885196de-cb67-427a-baa8-82f9b0fcd05f PRIVMSG #anderer :gut"],
            Chatnachrichten(socket));
    }

    [Fact]
    public async Task Nachricht_an_nicht_beigetretenen_Kanal_scheitert()
    {
        var socket = await VerbundenUndBeigetretenAsync("kanal");

        await Assert.ThrowsAsync<TwitchFehler>(() => _irc.NachrichtSendenAsync("fremd", "hallo", null, Ct));
        Assert.Empty(Chatnachrichten(socket));
    }

    [Fact]
    public async Task Verlassen_verwirft_den_Begrenzer_und_bricht_wartende_Sendungen_ab()
    {
        var socket = await VerbundenUndBeigetretenAsync("kanal");
        await _irc.NachrichtSendenAsync("kanal", "eins", null, Ct);
        var wartend = _irc.NachrichtSendenAsync("kanal", "zwei", null, Ct);
        await _zeit.TimerAsync(rest => rest == TimeSpan.FromSeconds(1), "Senderate je Kanal");

        await _irc.VerlassenAsync("kanal", Ct);

        var fehler = await Assert.ThrowsAsync<TwitchFehler>(() => wartend);
        Assert.IsType<ObjectDisposedException>(fehler.InnerException);
        Assert.DoesNotContain(TimeSpan.FromSeconds(1), _zeit.Restzeiten);
        Assert.Equal(["PRIVMSG #kanal :eins"], Chatnachrichten(socket));
        Assert.Contains("PART #kanal", socket.Gesendet);
        await Assert.ThrowsAsync<TwitchFehler>(() => _irc.NachrichtSendenAsync("kanal", "drei", null, Ct));
    }

    [Fact]
    public async Task Nachricht_senden_ohne_Verbindung_scheitert()
    {
        await Assert.ThrowsAsync<TwitchFehler>(() => _irc.NachrichtSendenAsync("kanal", "hallo", null, Ct));
    }

    [Fact]
    public async Task Hoechstens_eine_Nachricht_je_Sekunde_und_Kanal()
    {
        var socket = await VerbundenUndBeigetretenAsync("kanal", "anderer");
        await _irc.NachrichtSendenAsync("kanal", "eins", null, Ct);

        var zweite = _irc.NachrichtSendenAsync("kanal", "zwei", null, Ct);
        await _irc.NachrichtSendenAsync("anderer", "sofort", null, Ct);
        await _zeit.TimerAsync(rest => rest == TimeSpan.FromSeconds(1), "Senderate je Kanal");
        Assert.False(zweite.IsCompleted);

        _zeit.Advance(TimeSpan.FromSeconds(1));
        await zweite;
        Assert.Equal(["PRIVMSG #kanal :eins", "PRIVMSG #anderer :sofort", "PRIVMSG #kanal :zwei"], Chatnachrichten(socket));
    }

    [Fact]
    public async Task Stoppen_trennt_ohne_Neuaufbau()
    {
        var socket = await VerbindenAsync();

        await _irc.StoppenAsync();

        Assert.Equal(VerbindungsZustand.Getrennt, _irc.Zustand);
        Assert.True(socket.Geschlossen);
        Assert.True(socket.Verworfen);
        Assert.Empty(_zeit.Restzeiten);
        Assert.Equal(1, _fabrik.Anzahl);

        // Ein erneuter Start baut wieder auf.
        var neu = _irc.StartenAsync(Ct);
        (await AngemeldetAsync(2)).Empfange(Willkommen);
        await neu;
    }

    [Fact]
    public async Task Start_waehrend_des_Stoppens_wartet_und_ergibt_genau_eine_Sitzung()
    {
        var alter = await VerbindenAsync();
        var schliessen = new TaskCompletionSource();
        alter.SchliessenSperre = schliessen.Task;

        var stoppen = _irc.StoppenAsync();
        await alter.SchliessenBegonnenAsync();
        var starten = _irc.StartenAsync(Ct);

        // Solange die alte Sitzung noch schließt, entsteht keine neue.
        Assert.Equal(1, _fabrik.Anzahl);
        Assert.False(starten.IsCompleted);

        schliessen.SetResult();
        await stoppen;
        var neuer = await AngemeldetAsync(2);
        await neuer.EmpfangeUndWarteAsync(Willkommen);
        await starten;

        Assert.True(alter.Verworfen);
        Assert.Equal(2, _fabrik.Anzahl);
        Assert.Equal(VerbindungsZustand.Verbunden, _irc.Zustand);
    }

    [Fact]
    public async Task Schliessen_wartet_auf_ein_laufendes_Senden()
    {
        var socket = await VerbundenUndBeigetretenAsync("kanal");
        var senden = new TaskCompletionSource();
        socket.SendenSperre = senden.Task;

        var nachricht = _irc.NachrichtSendenAsync("kanal", "hängt", null, Ct);
        await socket.SendetGeradeAsync();
        socket.Empfange(":tmi.twitch.tv RECONNECT\r\n");

        // Die Sitzung endet, wartet mit dem Schließen aber auf das hängende Senden (höchstens die Schließfrist lang).
        await _zeit.TimerAsync(rest => rest == IrcVerbindung.Schliessfrist, "Schließfrist läuft");
        Assert.False(socket.SchliessenBegonnen);
        Assert.Equal(1, _fabrik.Anzahl);

        senden.SetResult();
        await nachricht;
        await AngemeldetAsync(2);
        Assert.True(socket.Geschlossen);
        Assert.False(socket.SchliessenNebenSenden);
    }

    [Fact]
    public async Task Scheiterndes_Schliessen_beendet_die_Sitzung_trotzdem_sauber()
    {
        var socket = await VerbindenAsync();
        socket.SchliessenFehler = new InvalidOperationException("Schließen neben Senden (Test)");

        socket.Empfange(":tmi.twitch.tv RECONNECT\r\n");

        var zweiter = await AngemeldetAsync(2);
        Assert.True(socket.Verworfen);
        await zweiter.EmpfangeUndWarteAsync(Willkommen);
        Assert.Equal(VerbindungsZustand.Verbunden, _irc.Zustand);
    }

    private async Task<FalscherWebSocket> VerbindenAsync()
    {
        var nummer = _fabrik.Anzahl + 1;
        var start = _irc.StartenAsync(Ct);
        var socket = await AngemeldetAsync(nummer);
        await socket.EmpfangeUndWarteAsync(Willkommen);
        await start;
        return socket;
    }

    /// <summary>Wartet, bis der n-te Socket CAP, PASS und NICK gesendet hat.</summary>
    private async Task<FalscherWebSocket> AngemeldetAsync(int nummer)
    {
        var socket = await _fabrik.VerbundenAsync(nummer);
        await socket.GesendetAsync(z => z.StartsWith("NICK ", StringComparison.Ordinal), $"Anmeldung auf Socket {nummer}");
        return socket;
    }

    /// <summary>Lässt den gerade gestellten Wächter-Timer ablaufen.</summary>
    private Task WaechterAblaufenLassenAsync() =>
        _zeit.VorstellenZuTimerAsync(rest => rest == IrcVerbindung.Waechterintervall, "Wächter gestellt");

    private List<IrcNachricht> Empfangen()
    {
        lock (_empfangen)
            return [.. _empfangen];
    }

    private IReadOnlyList<VerbindungsZustand> Zustaende() => _zustand.Verlauf;

    private async Task<FalscherWebSocket> VerbundenUndBeigetretenAsync(params string[] kanaele)
    {
        var socket = await VerbindenAsync();
        foreach (var kanal in kanaele)
            await _irc.BeitretenAsync(kanal, Ct);
        return socket;
    }

    /// <summary>Nur die Chatnachrichten, ohne Anmeldung, JOIN und PART.</summary>
    private static List<string> Chatnachrichten(FalscherWebSocket socket) =>
        [.. socket.Gesendet.Where(z => z.Contains("PRIVMSG #", StringComparison.Ordinal))];
}
