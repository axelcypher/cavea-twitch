using Cavea.Core.Chat;
using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Twitch;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Cavea.Core.Tests.Chat;

/// <remarks>
/// Taktgeber der Tests ist <see cref="FluesterDienst.Lesebereit"/>: Die Verbindungsschleife meldet sich vor jedem Lesen.
/// Nach k verarbeiteten Eingängen kommt sie genau k-mal wieder dort an, unabhängig davon, wie die Leser sie anliefern.
/// </remarks>
public sealed class FluesterDienstTests : IAsyncDisposable
{
    private static readonly Uri EventSub = new("wss://eventsub.wss.twitch.tv/ws");

    private readonly TestUhr _zeit = new();
    private readonly FalscheWebSocketFabrik _fabrik = new();
    private readonly ITwitchAnmeldung _anmeldung = TestWerte.Anmeldung();
    private readonly IHelixClient _helix = Substitute.For<IHelixClient>();
    private readonly ListenLogger<FluesterDienst> _logger = new();
    private readonly FluesterDienst _dienst;
    private readonly List<Fluesternachricht> _empfangen = [];
    private readonly Zustandsverlauf _zustand;

    public FluesterDienstTests()
    {
        _dienst = new FluesterDienst(_anmeldung, _helix, _fabrik, _zeit, _logger);
        _dienst.Empfangen += (_, nachricht) =>
        {
            lock (_empfangen)
                _empfangen.Add(nachricht);
        };
        _zustand = new Zustandsverlauf(() => _dienst.Zustand);
        _dienst.ZustandGeaendert += _zustand.Geaendert;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private int Lesebereit => _logger.Anzahl(FluesterDienst.Lesebereit);

    public async ValueTask DisposeAsync() => await _dienst.DisposeAsync();

    [Fact]
    public async Task Ohne_Anmeldung_kein_Start()
    {
        _anmeldung.Zugang.Returns((TwitchZugang?)null);

        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => _dienst.StartenAsync(Ct));
        Assert.Equal(0, _fabrik.Anzahl);
    }

    [Fact]
    public async Task Nach_dem_Willkommen_wird_sofort_abonniert()
    {
        var socket = await GestartetAsync();

        Assert.Equal(EventSub, socket.Adresse);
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
    public async Task Benachrichtigung_wird_zur_Fluesternachricht()
    {
        var socket = await GestartetAsync();

        await VerarbeitenAsync(socket, Fluestern("befa7b53-d79d-478f-86b9-120f112b044e", "a secret"));

        var nachricht = Assert.Single(Empfangen());
        Assert.Equal("some-whisper-id", nachricht.Id);
        Assert.Equal(new ChatNutzer("423374343", "glowillig", "glowillig", null), nachricht.Von);
        Assert.Equal(new ChatNutzer("424596340", "quotrok", "quotrok", null), nachricht.An);
        Assert.Equal("a secret", nachricht.Text);
        Assert.Equal(new DateTimeOffset(2024, 2, 23, 21, 12, 33, TimeSpan.Zero).AddTicks(7710052), nachricht.Zeit);
        Assert.False(nachricht.IstEigene);
    }

    [Fact]
    public async Task Doppelte_Nachrichten_werden_verworfen()
    {
        var socket = await GestartetAsync();

        await VerarbeitenAsync(socket, Fluestern("id-1", "eins"), Fluestern("id-1", "eins"), Fluestern("id-2", "zwei"));

        Assert.Equal(["eins", "zwei"], Empfangen().Select(n => n.Text));
    }

    [Fact]
    public async Task Unlesbare_und_fremde_Nachrichten_werden_uebergangen()
    {
        var socket = await GestartetAsync();

        await VerarbeitenAsync(
            socket,
            "kein json",
            """{"metadata":{"message_id":"x1","message_type":"notification","subscription_type":"channel.follow"},"payload":{"event":{"user_id":"1"}}}""",
            Fluestern("id-3", "danach"));

        Assert.Equal("danach", Assert.Single(Empfangen()).Text);
    }

    [Fact]
    public async Task Keepalive_haelt_die_Verbindung_und_Stille_baut_neu_auf()
    {
        var erster = await GestartetAsync();
        var frist = TimeSpan.FromSeconds(10) + FluesterDienst.KeepaliveZuschlag;

        _zeit.Advance(TimeSpan.FromSeconds(14));
        await VerarbeitenAsync(erster, Keepalive("k1"));

        // Das Keepalive hat die Frist neu gestellt; vierzehn weitere Sekunden lassen sie nicht ablaufen.
        Assert.Equal([frist], _zeit.Restzeiten);
        _zeit.Advance(TimeSpan.FromSeconds(14));
        Assert.Equal([TimeSpan.FromSeconds(1)], _zeit.Restzeiten);
        Assert.Equal(1, _fabrik.Anzahl);

        var zweiter = await NeuaufbauAsync(2, () => _zeit.Advance(TimeSpan.FromSeconds(1)));

        Assert.True(erster.Verworfen);
        Assert.Equal(EventSub, zweiter.Adresse);
        await VerarbeitenAsync(zweiter, Willkommen("w2", "sitzung-2"));
        Assert.Equal(VerbindungsZustand.Verbunden, _dienst.Zustand);
        await _helix.Received(1).EventSubAbonnierenAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>(), "sitzung-2", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reconnect_wechselt_ohne_Luecke_und_ohne_neues_Abonnement()
    {
        var alter = await GestartetAsync();

        await VerarbeitenAsync(alter, Neuverbinden("r1", "wss://eventsub.wss.twitch.tv/ws?id=neu"));
        var neuer = _fabrik.Letzter;
        Assert.Equal(2, _fabrik.Anzahl);
        Assert.Equal(new Uri("wss://eventsub.wss.twitch.tv/ws?id=neu"), neuer.Adresse);

        // Bis zum Willkommen der neuen Verbindung liefert die alte weiter.
        await VerarbeitenAsync(alter, Fluestern("n1", "noch alt"));
        Assert.Single(Empfangen());
        Assert.False(alter.Geschlossen);

        await VerarbeitenAsync(neuer, Willkommen("w2", "sitzung-1"));
        Assert.True(alter.Verworfen);
        await VerarbeitenAsync(neuer, Fluestern("n1", "noch alt"), Fluestern("n2", "schon neu"));

        Assert.Equal(["noch alt", "schon neu"], Empfangen().Select(n => n.Text));
        await _helix.Received(1).EventSubAbonnierenAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Equal(VerbindungsZustand.Verbunden, _dienst.Zustand);
    }

    [Fact]
    public async Task Gescheitertes_Schliessen_der_alten_Verbindung_raeumt_trotzdem_auf()
    {
        var alter = await GestartetAsync();
        alter.SchliessenFehler = new InvalidOperationException("Schließen scheitert (Test).");

        await VerarbeitenAsync(alter, Neuverbinden("r1", "wss://eventsub.wss.twitch.tv/ws?id=neu"));
        var neuer = _fabrik.Letzter;
        await VerarbeitenAsync(neuer, Willkommen("w2", "sitzung-1"));

        Assert.True(alter.Verworfen);
        await VerarbeitenAsync(neuer, Fluestern("n1", "weiter"));
        Assert.Equal("weiter", Assert.Single(Empfangen()).Text);
        Assert.Equal(VerbindungsZustand.Verbunden, _dienst.Zustand);
    }

    [Fact]
    public async Task Gescheitertes_Schliessen_beim_Abriss_raeumt_auf_und_baut_neu_auf()
    {
        var erster = await GestartetAsync();
        erster.SchliessenFehler = new InvalidOperationException("Schließen scheitert (Test).");

        var zweiter = await NeuaufbauAsync(2, () => erster.GegenseiteSchliesst(4003));

        Assert.True(erster.Verworfen);
        await VerarbeitenAsync(zweiter, Willkommen("w2", "sitzung-2"));
        Assert.Equal(VerbindungsZustand.Verbunden, _dienst.Zustand);
    }

    [Fact]
    public async Task Ungueltige_Neuverbindungsadresse_fuehrt_zum_Neuaufbau()
    {
        var alter = await GestartetAsync();

        var neuer = await NeuaufbauAsync(2, () => alter.Empfange(Neuverbinden("r1", "wss://boese.example.com/ws")));

        Assert.Equal(EventSub, neuer.Adresse);
    }

    [Fact]
    public async Task Schliessen_durch_Twitch_fuehrt_zum_Neuaufbau()
    {
        var socket = await GestartetAsync();

        await NeuaufbauAsync(2, () => socket.GegenseiteSchliesst(4003));

        Assert.True(socket.Verworfen);
        Assert.Equal(VerbindungsZustand.WiederVerbinden, _dienst.Zustand);
    }

    [Fact]
    public async Task Widerruf_beendet_den_Empfang()
    {
        var socket = await GestartetAsync();

        socket.Empfange("""
            {"metadata":{"message_id":"rv1","message_type":"revocation","message_timestamp":"2022-11-16T10:11:12.464757833Z","subscription_type":"user.whisper.message","subscription_version":"1"},
             "payload":{"subscription":{"id":"f1c2a387","status":"authorization_revoked","type":"user.whisper.message","version":"1","cost":0,"condition":{"user_id":"1000"},"transport":{"method":"websocket","session_id":"sitzung-1"},"created_at":"2022-11-16T10:11:12.464757833Z"}}}
            """);

        await _zustand.BisAsync(VerbindungsZustand.Getrennt);
        Assert.Empty(_zeit.Restzeiten);
        Assert.Equal(1, _fabrik.Anzahl);
        Assert.True(socket.Verworfen);
    }

    [Fact]
    public async Task Fehlende_Berechtigung_beendet_endgueltig()
    {
        _helix.EventSubAbonnierenAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new HelixFehler(403, "Dafür fehlt die Berechtigung.")));

        var start = _dienst.StartenAsync(Ct);
        var socket = await BereitAsync(1);
        socket.Empfange(Willkommen("w1", "sitzung-1"));

        var fehler = await Assert.ThrowsAsync<HelixFehler>(() => start);
        Assert.Equal(403, fehler.StatusCode);
        await _zustand.BisAsync(VerbindungsZustand.Getrennt);
        Assert.Empty(_zeit.Restzeiten);
        Assert.Equal(1, _fabrik.Anzahl);
    }

    [Fact]
    public async Task Voruebergehender_Abonnementfehler_wird_wiederholt()
    {
        _helix.EventSubAbonnierenAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new HelixFehler(0, "offline")), Task.CompletedTask);

        var start = _dienst.StartenAsync(Ct);
        var erster = await BereitAsync(1);
        var zweiter = await NeuaufbauAsync(2, () => erster.Empfange(Willkommen("w1", "sitzung-1")));
        await start;

        await VerarbeitenAsync(zweiter, Willkommen("w2", "sitzung-2"));
        Assert.Equal(VerbindungsZustand.Verbunden, _dienst.Zustand);
        await _helix.Received(2).EventSubAbonnierenAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ohne_Willkommen_gilt_die_Verbindung_als_tot()
    {
        var start = _dienst.StartenAsync(Ct);
        await BereitAsync(1);
        Assert.False(start.IsCompleted);

        await _zeit.VorstellenZuTimerAsync(rest => rest == FluesterDienst.Willkommensfrist, "Willkommensfrist");
        await start;

        Assert.Equal(VerbindungsZustand.WiederVerbinden, _dienst.Zustand);
    }

    [Fact]
    public async Task Senden_loest_den_Login_auf_und_meldet_die_eigene_Nachricht()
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
    public async Task Senden_an_unbekannten_oder_ungueltigen_Namen_scheitert()
    {
        _helix.NutzerNachLoginAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()).Returns([]);

        await Assert.ThrowsAsync<TwitchFehler>(() => _dienst.SendenAsync("gibtsnicht", "hallo", Ct));
        await Assert.ThrowsAsync<TwitchFehler>(() => _dienst.SendenAsync("kein name!", "hallo", Ct));
        await _helix.DidNotReceive().FluesternAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Empty(Empfangen());
    }

    [Fact]
    public async Task Sendefehler_wird_weitergereicht_ohne_eigene_Nachricht()
    {
        _helix.NutzerNachLoginAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns([new TwitchNutzer("456", "anna", "Anna", null, TestWerte.Start, null, null)]);
        _helix.FluesternAsync("456", "hallo", Arg.Any<CancellationToken>()).ThrowsAsync(new HelixFehler(401, "Telefonnummer fehlt."));

        await Assert.ThrowsAsync<HelixFehler>(() => _dienst.SendenAsync("anna", "hallo", Ct));
        Assert.Empty(Empfangen());
    }

    [Fact]
    public async Task Abmelden_beendet_den_Empfang()
    {
        var socket = await GestartetAsync();

        Abmelden();

        await _zustand.BisAsync(VerbindungsZustand.Getrennt);
        Assert.True(socket.Verworfen);
        Assert.Empty(_zeit.Restzeiten);
    }

    [Fact]
    public async Task Start_waehrend_des_Stoppens_wartet_und_ergibt_genau_einen_Empfang()
    {
        var erster = await GestartetAsync();
        var schliessen = new TaskCompletionSource();
        erster.SchliessenSperre = schliessen.Task;

        // Abmelden stoppt im Hintergrund; das Schließen der Verbindung hängt, bis der Test es freigibt.
        Abmelden();
        await erster.SchliessenBegonnenAsync();
        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _anmeldung.Zugang.Returns(TestWerte.Zugang(TestWerte.Start.AddHours(4)));

        var start = _dienst.StartenAsync(Ct);
        Assert.False(start.IsCompleted);
        Assert.Equal(1, _fabrik.Anzahl);

        var vorher = Lesebereit;
        schliessen.SetResult();
        var zweiter = await _fabrik.VerbundenAsync(2);
        await _logger.EreignisAsync(FluesterDienst.Lesebereit, vorher + 1);
        await VerarbeitenAsync(zweiter, Willkommen("w2", "sitzung-2"));
        await start;

        Assert.Equal(VerbindungsZustand.Verbunden, _dienst.Zustand);
        Assert.True(erster.Verworfen);
        Assert.Equal(2, _fabrik.Anzahl);
        Assert.Single(_zeit.Restzeiten);
    }

    [Fact]
    public async Task Start_kurz_nach_dem_Abmelden_geht_nicht_verloren()
    {
        var erster = await GestartetAsync();
        var vorher = Lesebereit;

        // Abmelden und sofort wieder starten: Der Start kann dem Stoppen im Hintergrund zuvorkommen oder ihm folgen.
        Abmelden();
        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _anmeldung.Zugang.Returns(TestWerte.Zugang(TestWerte.Start.AddHours(4)));
        var start = _dienst.StartenAsync(Ct);

        var zweiter = await _fabrik.VerbundenAsync(2);
        await _logger.EreignisAsync(FluesterDienst.Lesebereit, vorher + 1);
        Assert.True(erster.Verworfen);
        await VerarbeitenAsync(zweiter, Willkommen("w2", "sitzung-2"));
        await start;

        Assert.Equal(VerbindungsZustand.Verbunden, _dienst.Zustand);
        Assert.Equal(2, _fabrik.Anzahl);
    }

    /// <summary>Startet, beantwortet das Willkommen und wartet, bis der Dienst auf die nächste Nachricht wartet.</summary>
    private async Task<FalscherWebSocket> GestartetAsync()
    {
        var start = _dienst.StartenAsync(Ct);
        var socket = await BereitAsync(1);
        await VerarbeitenAsync(socket, Willkommen("96a3f3b5-5dec-4eed-908e-e11ee657416c", "sitzung-1"));
        await start;
        return socket;
    }

    /// <summary>Wartet, bis der <paramref name="nummer"/>-te Socket verbunden ist und die Schleife auf ihm liest.</summary>
    private async Task<FalscherWebSocket> BereitAsync(int nummer)
    {
        var socket = await _fabrik.VerbundenAsync(nummer);
        await _logger.EreignisAsync(FluesterDienst.Lesebereit, 1);
        return socket;
    }

    /// <summary>
    /// Löst mit <paramref name="abriss"/> das Ende der Sitzung aus, stellt die Uhr auf den Backoff und wartet, bis die
    /// neue Verbindung steht und gelesen wird.
    /// </summary>
    private async Task<FalscherWebSocket> NeuaufbauAsync(int nummer, Action abriss)
    {
        var vorher = Lesebereit;
        abriss();
        await _zeit.VorstellenZuTimerAsync(rest => rest > TimeSpan.Zero && rest <= FluesterDienst.BackoffBasis, "Backoff nach dem Abriss");
        var socket = await _fabrik.VerbundenAsync(nummer);
        await _logger.EreignisAsync(FluesterDienst.Lesebereit, vorher + 1);
        Assert.Equal(nummer, _fabrik.Anzahl);
        return socket;
    }

    /// <summary>Schiebt Nachrichten hinein und wartet, bis die Schleife alle verarbeitet hat und wieder liest.</summary>
    private async Task VerarbeitenAsync(FalscherWebSocket socket, params string[] nachrichten)
    {
        var vorher = Lesebereit;
        foreach (var nachricht in nachrichten)
            socket.Empfange(nachricht);
        await _logger.EreignisAsync(FluesterDienst.Lesebereit, vorher + nachrichten.Length);
    }

    private void Abmelden()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _anmeldung.Zugang.Returns((TwitchZugang?)null);
        _anmeldung.ZugangGeaendert += Raise.Event();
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
