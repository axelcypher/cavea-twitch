using Cavea.Core.Chat;
using Cavea.Core.Chat.Irc;
using Cavea.Core.Twitch;
using Cavea.Core.Tests.Twitch.Hilfen;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Chat.Irc;

public sealed class IrcVerbindungTests : IAsyncDisposable
{
    private const string Willkommen = ":tmi.twitch.tv 001 ich :Welcome, GLHF!\r\n";

    private readonly FakeTimeProvider _zeit = new(TestWerte.Start);
    private readonly FalscheWebSocketFabrik _fabrik = new();
    private readonly ITwitchAnmeldung _anmeldung = TestWerte.Anmeldung();
    private readonly IrcVerbindung _irc;
    private readonly List<IrcNachricht> _empfangen = [];
    private readonly List<VerbindungsZustand> _zustaende = [];

    public IrcVerbindungTests()
    {
        _irc = new IrcVerbindung(_anmeldung, _fabrik, _zeit, NullLogger.Instance);
        _irc.NachrichtEmpfangen += (_, n) =>
        {
            lock (_empfangen)
                _empfangen.Add(n);
        };
        _irc.ZustandGeaendert += (_, _) =>
        {
            lock (_zustaende)
                _zustaende.Add(_irc.Zustand);
        };
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _irc.DisposeAsync();

    [Fact]
    public async Task MeldetSichMitTagsCommandsTokenUndLoginAn()
    {
        var socket = await VerbindenAsync();

        Assert.Equal(TwitchAdressen.Irc, socket.Adresse);
        Assert.Equal(["CAP REQ :twitch.tv/tags twitch.tv/commands", "PASS oauth:zugriff-1", "NICK ich"], socket.Gesendet);
        Assert.Equal(VerbindungsZustand.Verbunden, _irc.Zustand);
        Assert.Equal([VerbindungsZustand.Verbindet, VerbindungsZustand.Verbunden], Zustaende());
    }

    [Fact]
    public async Task PingWirdMitPongBeantwortet()
    {
        var socket = await VerbindenAsync();

        socket.Empfange("PING :tmi.twitch.tv\r\n");

        await Warten.BisAsync(() => socket.Gesendet.Contains("PONG :tmi.twitch.tv"));
        Assert.Empty(Empfangen());
    }

    [Fact]
    public async Task NachrichtenWerdenEinzelnWeitergereicht()
    {
        var socket = await VerbindenAsync();

        socket.Empfange("@room-id=1 :tmi.twitch.tv ROOMSTATE #a\r\n:x!x@x.tmi.twitch.tv PRIVMSG #a :hallo\r\n");

        await Warten.BisAsync(() => Empfangen().Count == 2);
        Assert.Equal(["ROOMSTATE", "PRIVMSG"], Empfangen().Select(n => n.Kommando));
    }

    [Fact]
    public async Task VorgemerkteKanaeleWerdenNachDerAnmeldungBetreten()
    {
        await _irc.BeitretenAsync("eins", Ct);
        await _irc.BeitretenAsync("eins", Ct);
        await _irc.BeitretenAsync("zwei", Ct);

        var socket = await VerbindenAsync();

        await Warten.BisAsync(() => socket.Gesendet.Count == 5);
        Assert.Equal(["JOIN #eins", "JOIN #zwei"], socket.Gesendet.Skip(3));
    }

    [Fact]
    public async Task BeitretenUndVerlassenImVerbundenenZustand()
    {
        var socket = await VerbindenAsync();

        await _irc.BeitretenAsync("drei", Ct);
        await _irc.VerlassenAsync("drei", Ct);
        await _irc.VerlassenAsync("nie_beigetreten", Ct);

        Assert.Equal(["JOIN #drei", "PART #drei"], socket.Gesendet.Skip(3));
    }

    [Theory]
    [InlineData("Gross")]
    [InlineData("#kanal")]
    [InlineData("")]
    [InlineData("viel_zu_lang_fuer_einen_twitch_login")]
    public async Task UngueltigeLoginsWerdenAbgewiesen(string login) =>
        await Assert.ThrowsAsync<ArgumentException>(() => _irc.BeitretenAsync(login, Ct));

    [Fact]
    public async Task ReconnectBautMitFrischemTokenNeuAufUndTrittWiederBei()
    {
        await _irc.BeitretenAsync("eins", Ct);
        var erster = await VerbindenAsync();
        _anmeldung.GueltigesTokenAsync(Arg.Any<CancellationToken>()).Returns("zugriff-2");

        erster.Empfange(":tmi.twitch.tv RECONNECT\r\n");

        var zweiter = await SocketAsync(2);
        Assert.True(erster.Verworfen);
        Assert.Contains("PASS oauth:zugriff-2", zweiter.Gesendet);
        Assert.Equal(VerbindungsZustand.WiederVerbinden, _irc.Zustand);

        zweiter.Empfange(Willkommen);
        await Warten.BisAsync(() => zweiter.Gesendet.Contains("JOIN #eins"));
        Assert.Equal(VerbindungsZustand.Verbunden, _irc.Zustand);
    }

    [Fact]
    public async Task VerbindungsabrissFuehrtNachBackoffZumNeuaufbau()
    {
        await _irc.BeitretenAsync("eins", Ct);
        var erster = await VerbindenAsync();

        erster.Abbrechen();

        await Warten.BisAsync(() => _irc.Zustand == VerbindungsZustand.WiederVerbinden);
        await Warten.BisAsync(() => _fabrik.Anzahl == 2, () => _zeit.Advance(TimeSpan.FromMilliseconds(250)));
        var zweiter = await SocketAsync(2);
        zweiter.Empfange(Willkommen);
        await Warten.BisAsync(() => zweiter.Gesendet.Contains("JOIN #eins"));
    }

    [Fact]
    public async Task ScheiternderAufbauWirdMitWachsendemAbstandWiederholt()
    {
        _fabrik.Vorbereiten(new FalscherWebSocket { VerbindenFehler = new IOException("kein Netz") });
        _fabrik.Vorbereiten(new FalscherWebSocket { VerbindenFehler = new IOException("kein Netz") });

        // Der erste gescheiterte Versuch beendet das Warten, der Neuaufbau läuft weiter.
        await _irc.StartenAsync(Ct);
        Assert.Equal(VerbindungsZustand.WiederVerbinden, _irc.Zustand);

        await Warten.BisAsync(() => _fabrik.Anzahl == 3, () => _zeit.Advance(TimeSpan.FromMilliseconds(250)));
        var dritter = await SocketAsync(3);
        dritter.Empfange(Willkommen);
        await Warten.BisAsync(() => _irc.Zustand == VerbindungsZustand.Verbunden);
    }

    [Fact]
    public async Task AbgelehnteAnmeldungWirdMitErneuertemTokenWiederholt()
    {
        var start = _irc.StartenAsync(Ct);
        var erster = await SocketAsync(1);
        _anmeldung.GueltigesTokenAsync(Arg.Any<CancellationToken>()).Returns("neu-zugriff-1");

        erster.Empfange(":tmi.twitch.tv NOTICE * :Login authentication failed\r\n");

        var zweiter = await SocketAsync(2);
        await _anmeldung.Received(1).ErneuernNachAblehnungAsync("zugriff-1", Arg.Any<CancellationToken>());
        Assert.Contains("PASS oauth:neu-zugriff-1", zweiter.Gesendet);
        zweiter.Empfange(Willkommen);
        await start;
        Assert.Equal(VerbindungsZustand.Verbunden, _irc.Zustand);
    }

    [Fact]
    public async Task ZweimalAbgelehnteAnmeldungTrenntEndgueltig()
    {
        TwitchFehler? gemeldet = null;
        _irc.AnmeldungGescheitert += (_, fehler) => gemeldet = fehler;
        var start = _irc.StartenAsync(Ct);

        (await SocketAsync(1)).Empfange(":tmi.twitch.tv NOTICE * :Login authentication failed\r\n");
        (await SocketAsync(2)).Empfange(":tmi.twitch.tv NOTICE * :Improperly formatted auth\r\n");

        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => start);
        await Warten.BisAsync(() => _irc.Zustand == VerbindungsZustand.Getrennt);
        Assert.NotNull(gemeldet);
        _zeit.Advance(TimeSpan.FromMinutes(5));
        await Warten.KurzAsync();
        Assert.Equal(2, _fabrik.Anzahl);
    }

    [Fact]
    public async Task OhneAnmeldungKeineVerbindung()
    {
        _anmeldung.GueltigesTokenAsync(Arg.Any<CancellationToken>()).Returns<string>(_ => throw new TwitchAnmeldeFehler("Nicht angemeldet."));

        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => _irc.StartenAsync(Ct));
        Assert.Equal(0, _fabrik.Anzahl);
        await Warten.BisAsync(() => _irc.Zustand == VerbindungsZustand.Getrennt);
    }

    [Fact]
    public async Task StilleFuehrtErstZumPingUndDannZumNeuaufbau()
    {
        var socket = await VerbindenAsync();

        await Warten.BisAsync(() => socket.Gesendet.Contains("PING :tmi.twitch.tv"), () => _zeit.Advance(IrcVerbindung.Waechterintervall));
        Assert.True(_zeit.GetUtcNow() - TestWerte.Start >= IrcVerbindung.PingNachStille);
        Assert.Equal(1, _fabrik.Anzahl);

        await Warten.BisAsync(() => _fabrik.Anzahl == 2, () => _zeit.Advance(IrcVerbindung.Waechterintervall));
        Assert.True(_zeit.GetUtcNow() - TestWerte.Start >= IrcVerbindung.Totzeit);
    }

    [Fact]
    public async Task VerkehrHaeltDieVerbindungAm()
    {
        var socket = await VerbindenAsync();

        for (var i = 0; i < 40; i++)
        {
            _zeit.Advance(IrcVerbindung.Waechterintervall);
            socket.Empfange(":x!x@x.tmi.twitch.tv PRIVMSG #a :noch da\r\n");
            var erwartet = i + 1;
            await Warten.BisAsync(() => Empfangen().Count == erwartet);
        }

        Assert.Equal(1, _fabrik.Anzahl);
        Assert.DoesNotContain("PING :tmi.twitch.tv", socket.Gesendet);
    }

    [Fact]
    public async Task NachrichtSendenMitAntwortTagUndOhneZeilenumbrueche()
    {
        var socket = await VerbindenAsync();

        await _irc.NachrichtSendenAsync("kanal", "hallo\r\nPRIVMSG #anderer :böse", null, Ct);
        await _irc.NachrichtSendenAsync("anderer", "gut", "885196de-cb67-427a-baa8-82f9b0fcd05f", Ct);

        Assert.Equal(
            ["PRIVMSG #kanal :hallo PRIVMSG #anderer :böse", "@reply-parent-msg-id=885196de-cb67-427a-baa8-82f9b0fcd05f PRIVMSG #anderer :gut"],
            socket.Gesendet.Skip(3));
    }

    [Fact]
    public async Task NachrichtSendenOhneVerbindungScheitert()
    {
        await Assert.ThrowsAsync<TwitchFehler>(() => _irc.NachrichtSendenAsync("kanal", "hallo", null, Ct));
    }

    [Fact]
    public async Task HoechstensEineNachrichtJeSekundeUndKanal()
    {
        var socket = await VerbindenAsync();
        await _irc.NachrichtSendenAsync("kanal", "eins", null, Ct);

        var zweite = _irc.NachrichtSendenAsync("kanal", "zwei", null, Ct);
        await _irc.NachrichtSendenAsync("anderer", "sofort", null, Ct);
        await Warten.KurzAsync();
        Assert.False(zweite.IsCompleted);

        _zeit.Advance(TimeSpan.FromSeconds(1));
        await zweite;
        Assert.Equal(["PRIVMSG #kanal :eins", "PRIVMSG #anderer :sofort", "PRIVMSG #kanal :zwei"], socket.Gesendet.Skip(3));
    }

    [Fact]
    public async Task StoppenTrenntOhneNeuaufbau()
    {
        var socket = await VerbindenAsync();

        await _irc.StoppenAsync();

        Assert.Equal(VerbindungsZustand.Getrennt, _irc.Zustand);
        Assert.True(socket.Geschlossen);
        _zeit.Advance(TimeSpan.FromMinutes(10));
        await Warten.KurzAsync();
        Assert.Equal(1, _fabrik.Anzahl);

        // Ein erneuter Start baut wieder auf.
        var neu = _irc.StartenAsync(Ct);
        (await SocketAsync(2)).Empfange(Willkommen);
        await neu;
    }

    private async Task<FalscherWebSocket> VerbindenAsync()
    {
        var nummer = _fabrik.Anzahl + 1;
        var start = _irc.StartenAsync(Ct);
        var socket = await SocketAsync(nummer);
        socket.Empfange(Willkommen);
        await start;
        await Warten.BisAsync(() => _irc.Zustand == VerbindungsZustand.Verbunden);
        return socket;
    }

    /// <summary>Wartet, bis der n-te Socket angemeldet ist (CAP, PASS, NICK gesendet).</summary>
    private async Task<FalscherWebSocket> SocketAsync(int nummer)
    {
        await Warten.BisAsync(() => _fabrik.Anzahl >= nummer && _fabrik.Sockets[nummer - 1].Gesendet.Count >= 3, beschreibung: $"Socket {nummer}");
        return _fabrik.Sockets[nummer - 1];
    }

    private List<IrcNachricht> Empfangen()
    {
        lock (_empfangen)
            return [.. _empfangen];
    }

    private List<VerbindungsZustand> Zustaende()
    {
        lock (_zustaende)
            return [.. _zustaende];
    }
}
