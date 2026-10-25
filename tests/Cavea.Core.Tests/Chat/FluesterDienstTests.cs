using Cavea.Core.Chat;
using Cavea.Core.Twitch;
using Cavea.Core.Tests.Twitch.Hilfen;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Cavea.Core.Tests.Chat;

public sealed class FluesterDienstTests : IAsyncDisposable
{
    private readonly FakeTimeProvider _zeit = new(TestWerte.Start);
    private readonly FalscheWebSocketFabrik _fabrik = new();
    private readonly ITwitchAnmeldung _anmeldung = TestWerte.Anmeldung();
    private readonly IHelixClient _helix = Substitute.For<IHelixClient>();
    private readonly FluesterDienst _dienst;
    private readonly List<Fluesternachricht> _empfangen = [];

    public FluesterDienstTests()
    {
        _dienst = new FluesterDienst(_anmeldung, _helix, _fabrik, _zeit, NullLogger<FluesterDienst>.Instance);
        _dienst.Empfangen += (_, nachricht) =>
        {
            lock (_empfangen)
                _empfangen.Add(nachricht);
        };
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _dienst.DisposeAsync();

    [Fact]
    public async Task OhneAnmeldungKeinStart()
    {
        _anmeldung.Zugang.Returns((TwitchZugang?)null);

        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => _dienst.StartenAsync(Ct));
        Assert.Equal(0, _fabrik.Anzahl);
    }

    [Fact]
    public async Task NachDemWillkommenWirdSofortAbonniert()
    {
        var socket = await GestartetAsync();

        Assert.Equal(new Uri("wss://eventsub.wss.twitch.tv/ws"), socket.Adresse);
        await _helix.Received(1).EventSubAbonnierenAsync(
            "user.whisper.message",
            "1",
            Arg.Is<IReadOnlyDictionary<string, string>>(b => b.Count == 1 && b["user_id"] == "1000"),
            "sitzung-1",
            Arg.Any<CancellationToken>());
        Assert.Equal(VerbindungsZustand.Verbunden, _dienst.Zustand);
        Assert.Empty(socket.Gesendet);
    }

    [Fact]
    public async Task BenachrichtigungWirdZurFluesternachricht()
    {
        var socket = await GestartetAsync();

        socket.Empfange(Fluestern("befa7b53-d79d-478f-86b9-120f112b044e", "a secret"));

        var nachricht = await NachrichtAsync();
        Assert.Equal("some-whisper-id", nachricht.Id);
        Assert.Equal(new ChatNutzer("423374343", "glowillig", "glowillig", null), nachricht.Von);
        Assert.Equal(new ChatNutzer("424596340", "quotrok", "quotrok", null), nachricht.An);
        Assert.Equal("a secret", nachricht.Text);
        Assert.Equal(new DateTimeOffset(2024, 2, 23, 21, 12, 33, TimeSpan.Zero).AddTicks(7710052), nachricht.Zeit);
        Assert.False(nachricht.IstEigene);
    }

    [Fact]
    public async Task DoppelteNachrichtenWerdenVerworfen()
    {
        var socket = await GestartetAsync();

        socket.Empfange(Fluestern("id-1", "eins"));
        socket.Empfange(Fluestern("id-1", "eins"));
        socket.Empfange(Fluestern("id-2", "zwei"));

        await Warten.BisAsync(() => Empfangen().Count == 2);
        await Warten.KurzAsync();
        Assert.Equal(["eins", "zwei"], Empfangen().Select(n => n.Text));
    }

    [Fact]
    public async Task UnlesbareUndFremdeNachrichtenWerdenUebergangen()
    {
        var socket = await GestartetAsync();

        socket.Empfange("kein json");
        socket.Empfange("""{"metadata":{"message_id":"x1","message_type":"notification","subscription_type":"channel.follow"},"payload":{"event":{"user_id":"1"}}}""");
        socket.Empfange(Fluestern("id-3", "danach"));

        Assert.Equal("danach", (await NachrichtAsync()).Text);
        Assert.Single(Empfangen());
    }

    [Fact]
    public async Task KeepaliveHaeltDieVerbindungUndStilleBautNeuAuf()
    {
        var erster = await GestartetAsync();

        _zeit.Advance(TimeSpan.FromSeconds(14));
        erster.Empfange(Keepalive("k1"));
        await Warten.KurzAsync();
        _zeit.Advance(TimeSpan.FromSeconds(14));
        await Warten.KurzAsync();
        Assert.Equal(1, _fabrik.Anzahl);

        // Keepalive 10 s plus 5 s Spielraum seit der letzten Nachricht.
        _zeit.Advance(TimeSpan.FromSeconds(2));
        await Warten.BisAsync(() => Verbunden(2), () => _zeit.Advance(TimeSpan.FromMilliseconds(250)));
        Assert.True(erster.Verworfen);

        var zweiter = _fabrik.Letzter;
        Assert.Equal(new Uri("wss://eventsub.wss.twitch.tv/ws"), zweiter.Adresse);
        zweiter.Empfange(Willkommen("w2", "sitzung-2"));
        await Warten.BisAsync(() => _dienst.Zustand == VerbindungsZustand.Verbunden);
        await _helix.Received(1).EventSubAbonnierenAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>(), "sitzung-2", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReconnectWechseltOhneLueckeUndOhneNeuesAbonnement()
    {
        var alter = await GestartetAsync();

        alter.Empfange(Neuverbinden("r1", "wss://eventsub.wss.twitch.tv/ws?id=neu"));
        await Warten.BisAsync(() => Verbunden(2));
        var neuer = _fabrik.Letzter;
        Assert.Equal(new Uri("wss://eventsub.wss.twitch.tv/ws?id=neu"), neuer.Adresse);

        // Bis zum Willkommen der neuen Verbindung liefert die alte weiter.
        alter.Empfange(Fluestern("n1", "noch alt"));
        await Warten.BisAsync(() => Empfangen().Count == 1);
        Assert.False(alter.Geschlossen);

        neuer.Empfange(Willkommen("w2", "sitzung-1"));
        await Warten.BisAsync(() => alter.Verworfen);
        neuer.Empfange(Fluestern("n1", "noch alt"));
        neuer.Empfange(Fluestern("n2", "schon neu"));

        await Warten.BisAsync(() => Empfangen().Count == 2);
        await Warten.KurzAsync();
        Assert.Equal(["noch alt", "schon neu"], Empfangen().Select(n => n.Text));
        await _helix.Received(1).EventSubAbonnierenAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Equal(VerbindungsZustand.Verbunden, _dienst.Zustand);
    }

    [Fact]
    public async Task UngueltigeNeuverbindungsadresseFuehrtZumNeuaufbau()
    {
        var alter = await GestartetAsync();

        alter.Empfange(Neuverbinden("r1", "wss://boese.example.com/ws"));

        await Warten.BisAsync(() => Verbunden(2), () => _zeit.Advance(TimeSpan.FromMilliseconds(250)));
        Assert.Equal(new Uri("wss://eventsub.wss.twitch.tv/ws"), _fabrik.Letzter.Adresse);
    }

    [Fact]
    public async Task WiderrufBeendetDenEmpfang()
    {
        var socket = await GestartetAsync();

        socket.Empfange("""
            {"metadata":{"message_id":"rv1","message_type":"revocation","message_timestamp":"2022-11-16T10:11:12.464757833Z","subscription_type":"user.whisper.message","subscription_version":"1"},
             "payload":{"subscription":{"id":"f1c2a387","status":"authorization_revoked","type":"user.whisper.message","version":"1","cost":0,"condition":{"user_id":"1000"},"transport":{"method":"websocket","session_id":"sitzung-1"},"created_at":"2022-11-16T10:11:12.464757833Z"}}}
            """);

        await Warten.BisAsync(() => _dienst.Zustand == VerbindungsZustand.Getrennt);
        _zeit.Advance(TimeSpan.FromMinutes(5));
        await Warten.KurzAsync();
        Assert.Equal(1, _fabrik.Anzahl);
    }

    [Fact]
    public async Task SchliessenDurchTwitchFuehrtZumNeuaufbau()
    {
        var socket = await GestartetAsync();

        socket.GegenseiteSchliesst(4003);

        await Warten.BisAsync(() => _dienst.Zustand == VerbindungsZustand.WiederVerbinden);
        await Warten.BisAsync(() => Verbunden(2), () => _zeit.Advance(TimeSpan.FromMilliseconds(250)));
    }

    [Fact]
    public async Task FehlendeBerechtigungBeendetEndgueltig()
    {
        _helix.EventSubAbonnierenAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new HelixFehler(403, "Dafür fehlt die Berechtigung.")));

        var start = _dienst.StartenAsync(Ct);
        await Warten.BisAsync(() => Verbunden(1));
        _fabrik.Letzter.Empfange(Willkommen("w1", "sitzung-1"));

        var fehler = await Assert.ThrowsAsync<HelixFehler>(() => start);
        Assert.Equal(403, fehler.StatusCode);
        await Warten.BisAsync(() => _dienst.Zustand == VerbindungsZustand.Getrennt);
        _zeit.Advance(TimeSpan.FromMinutes(5));
        await Warten.KurzAsync();
        Assert.Equal(1, _fabrik.Anzahl);
    }

    [Fact]
    public async Task VoruebergehenderAbonnementFehlerWirdWiederholt()
    {
        _helix.EventSubAbonnierenAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new HelixFehler(0, "offline")), Task.CompletedTask);

        var start = _dienst.StartenAsync(Ct);
        await Warten.BisAsync(() => Verbunden(1));
        _fabrik.Letzter.Empfange(Willkommen("w1", "sitzung-1"));
        await start;
        Assert.Equal(VerbindungsZustand.WiederVerbinden, _dienst.Zustand);

        await Warten.BisAsync(() => Verbunden(2), () => _zeit.Advance(TimeSpan.FromMilliseconds(250)));
        _fabrik.Letzter.Empfange(Willkommen("w2", "sitzung-2"));
        await Warten.BisAsync(() => _dienst.Zustand == VerbindungsZustand.Verbunden);
    }

    [Fact]
    public async Task OhneWillkommenGiltDieVerbindungAlsTot()
    {
        var start = _dienst.StartenAsync(Ct);
        await Warten.BisAsync(() => Verbunden(1));

        await Warten.BisAsync(() => start.IsCompleted, () => _zeit.Advance(TimeSpan.FromSeconds(1)));
        await start;

        Assert.True(_zeit.GetUtcNow() - TestWerte.Start >= FluesterDienst.Willkommensfrist);
        Assert.Equal(VerbindungsZustand.WiederVerbinden, _dienst.Zustand);
    }

    [Fact]
    public async Task SendenLoestDenLoginAufUndMeldetDieEigeneNachricht()
    {
        _helix.NutzerNachLoginAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns([new TwitchNutzer("456", "anna", "Anna", null, TestWerte.Start, null, null)]);

        await _dienst.SendenAsync("@Anna", "hallo", Ct);

        await _helix.Received(1).NutzerNachLoginAsync(Arg.Is<IEnumerable<string>>(l => l.Single() == "anna"), Arg.Any<CancellationToken>());
        await _helix.Received(1).FluesternAsync("456", "hallo", Arg.Any<CancellationToken>());
        var eigene = Assert.Single(Empfangen());
        Assert.True(eigene.IstEigene);
        Assert.Equal(new ChatNutzer("1000", "ich", "Ich", null), eigene.Von);
        Assert.Equal(new ChatNutzer("456", "anna", "Anna", null), eigene.An);
        Assert.Equal(TestWerte.Start, eigene.Zeit);
    }

    [Fact]
    public async Task SendenAnUnbekanntenOderUngueltigenNamenScheitert()
    {
        _helix.NutzerNachLoginAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()).Returns([]);

        await Assert.ThrowsAsync<TwitchFehler>(() => _dienst.SendenAsync("gibtsnicht", "hallo", Ct));
        await Assert.ThrowsAsync<TwitchFehler>(() => _dienst.SendenAsync("kein name!", "hallo", Ct));
        await _helix.DidNotReceive().FluesternAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Empty(Empfangen());
    }

    [Fact]
    public async Task SendefehlerWirdWeitergereichtOhneEigeneNachricht()
    {
        _helix.NutzerNachLoginAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns([new TwitchNutzer("456", "anna", "Anna", null, TestWerte.Start, null, null)]);
        _helix.FluesternAsync("456", "hallo", Arg.Any<CancellationToken>()).ThrowsAsync(new HelixFehler(401, "Telefonnummer fehlt."));

        await Assert.ThrowsAsync<HelixFehler>(() => _dienst.SendenAsync("anna", "hallo", Ct));
        Assert.Empty(Empfangen());
    }

    [Fact]
    public async Task AbmeldenBeendetDenEmpfang()
    {
        await GestartetAsync();

        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _anmeldung.Zugang.Returns((TwitchZugang?)null);
        _anmeldung.ZugangGeaendert += Raise.Event();

        await Warten.BisAsync(() => _dienst.Zustand == VerbindungsZustand.Getrennt);
        Assert.True(_fabrik.Letzter.Verworfen);
    }

    private async Task<FalscherWebSocket> GestartetAsync()
    {
        var start = _dienst.StartenAsync(Ct);
        await Warten.BisAsync(() => Verbunden(1));
        var socket = _fabrik.Letzter;
        socket.Empfange(Willkommen("96a3f3b5-5dec-4eed-908e-e11ee657416c", "sitzung-1"));
        await start;
        await Warten.KurzAsync();
        return socket;
    }

    /// <summary>Genau so viele Sockets gibt es und der letzte hat seinen Verbindungsaufbau begonnen.</summary>
    private bool Verbunden(int anzahl) => _fabrik.Anzahl == anzahl && _fabrik.Letzter.Adresse is not null;

    private async Task<Fluesternachricht> NachrichtAsync()
    {
        await Warten.BisAsync(() => Empfangen().Count > 0);
        return Empfangen()[^1];
    }

    private List<Fluesternachricht> Empfangen()
    {
        lock (_empfangen)
            return [.. _empfangen];
    }

    private static string Willkommen(string nachrichtId, string sitzungsId) => """
        {"metadata":{"message_id":"§nachrichtId","message_type":"session_welcome","message_timestamp":"2023-07-19T14:56:51.634234626Z"},
         "payload":{"session":{"id":"§sitzungsId","status":"connected","connected_at":"2023-07-19T14:56:51.616329898Z","keepalive_timeout_seconds":10,"reconnect_url":null}}}
        """
        .Replace("§nachrichtId", nachrichtId, StringComparison.Ordinal)
        .Replace("§sitzungsId", sitzungsId, StringComparison.Ordinal);

    private static string Keepalive(string nachrichtId) => """
        {"metadata":{"message_id":"§nachrichtId","message_type":"session_keepalive","message_timestamp":"2023-07-19T10:11:12.634234626Z"},"payload":{}}
        """
        .Replace("§nachrichtId", nachrichtId, StringComparison.Ordinal);

    private static string Neuverbinden(string nachrichtId, string adresse) => """
        {"metadata":{"message_id":"§nachrichtId","message_type":"session_reconnect","message_timestamp":"2022-11-18T09:10:11.634234626Z"},
         "payload":{"session":{"id":"sitzung-1","status":"reconnecting","keepalive_timeout_seconds":null,"reconnect_url":"§adresse","connected_at":"2022-11-16T10:11:12.634234626Z"}}}
        """
        .Replace("§nachrichtId", nachrichtId, StringComparison.Ordinal)
        .Replace("§adresse", adresse, StringComparison.Ordinal);

    private static string Fluestern(string nachrichtId, string text) => """
        {"metadata":{"message_id":"§nachrichtId","message_type":"notification","message_timestamp":"2024-02-23T21:12:33.771005262Z","subscription_type":"user.whisper.message","subscription_version":"1"},
         "payload":{"subscription":{"id":"7297f7eb-3bf5-461f-8ae6-7cd7781ebce3","status":"enabled","type":"user.whisper.message","version":"1","condition":{"user_id":"423374343"},"transport":{"method":"websocket","session_id":"sitzung-1"},"created_at":"2024-02-23T21:12:33.771005262Z"},
                    "event":{"from_user_id":"423374343","from_user_login":"glowillig","from_user_name":"glowillig","to_user_id":"424596340","to_user_login":"quotrok","to_user_name":"quotrok","whisper_id":"some-whisper-id","whisper":{"text":"§text"}}}}
        """
        .Replace("§nachrichtId", nachrichtId, StringComparison.Ordinal)
        .Replace("§text", text, StringComparison.Ordinal);
}
