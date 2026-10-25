using System.Net;
using System.Text.Json;
using Cavea.Core.Emotes;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Cavea.Core.Tests.Twitch.Hilfen;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Twitch;

public sealed class HelixClientTests
{
    private readonly FakeTimeProvider _zeit = new(TestWerte.Start);
    private readonly ITwitchAnmeldung _anmeldung = TestWerte.Anmeldung();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnfragenTragenClientIdUndBearerToken()
    {
        var (helix, handler) = Client(_ => FalscherHttpHandler.Json("""{"data":[]}"""));

        await helix.GlobaleBadgesAsync(Ct);

        var anfrage = Assert.Single(handler.Anfragen);
        Assert.Equal("https://api.twitch.tv/helix/chat/badges/global", anfrage.Adresse.ToString());
        Assert.Equal(TestWerte.ClientId, anfrage.ClientId);
        Assert.Equal("Bearer zugriff-1", anfrage.Autorisierung);
    }

    [Fact]
    public async Task OhneClientIdKonfigurationsfehler()
    {
        var handler = new FalscherHttpHandler(_ => FalscherHttpHandler.Json("""{"data":[]}"""));
        var helix = new HelixClient(handler.AlsFabrik(), _anmeldung, TestWerte.Einstellungen(clientId: null), _zeit, NullLogger<HelixClient>.Instance);

        await Assert.ThrowsAsync<TwitchKonfigurationsFehler>(() => helix.GlobaleBadgesAsync(Ct));
    }

    [Fact]
    public async Task NutzerWerdenInBloeckenZu100Abgefragt()
    {
        var (helix, handler) = Client(anfrage => FalscherHttpHandler.Json(NutzerSeite(anfrage.Parameter("login"))));
        var logins = Enumerable.Range(0, 250).Select(i => $"Nutzer{i}").Append("nutzer0").Append(" ").ToList();

        var nutzer = await helix.NutzerNachLoginAsync(logins, Ct);

        Assert.Equal([100, 100, 50], handler.Anfragen.Select(a => a.Parameter("login").Count));
        Assert.Equal(250, nutzer.Count);
        Assert.Equal("nutzer0", handler.Anfragen[0].Parameter("login")[0]);
        Assert.Equal(new TwitchNutzer("id-nutzer7", "nutzer7", "Nutzer7", new Uri("https://static-cdn.jtvnw.net/bild.png"), new DateTimeOffset(2016, 12, 14, 20, 32, 28, TimeSpan.Zero), null, "partner"), nutzer[7]);
    }

    [Fact]
    public async Task NutzerNachIdBehaeltGrossKleinschreibung()
    {
        var (helix, handler) = Client(_ => FalscherHttpHandler.Json("""{"data":[]}"""));

        await helix.NutzerNachIdAsync(["Abc", "141981764"], Ct);

        Assert.Equal(["Abc", "141981764"], handler.Anfragen.Single().Parameter("id"));
    }

    [Fact]
    public async Task LeereListeFragtNichtAn()
    {
        var (helix, handler) = Client(_ => throw new InvalidOperationException("darf nicht passieren"));

        Assert.Empty(await helix.NutzerNachLoginAsync([], Ct));
        Assert.Empty(await helix.LiveStatusAsync([], Ct));
        Assert.Empty(handler.Anfragen);
    }

    [Fact]
    public async Task LiveStatusEnthaeltOfflineKanaeleInEingabereihenfolge()
    {
        var (helix, handler) = Client(_ => FalscherHttpHandler.Json("""
            {"data":[{"id":"40952121085","user_id":"2","user_login":"zwei","user_name":"Zwei","game_id":"21779","game_name":"League of Legends","type":"live","title":"Hallo Welt","tags":[],"viewer_count":7834,"started_at":"2026-10-25T10:00:00Z","language":"de","thumbnail_url":"x","is_mature":false}],
             "pagination":{}}
            """));

        var status = await helix.LiveStatusAsync(["1", "2", "3"], Ct);

        var anfrage = handler.Anfragen.Single();
        Assert.Equal(["1", "2", "3"], anfrage.Parameter("user_id"));
        Assert.Equal(["live"], anfrage.Parameter("type"));
        Assert.Equal(["100"], anfrage.Parameter("first"));
        Assert.Equal(
            [
                LiveStatus.Offline("1"),
                new LiveStatus("2", true, "Hallo Welt", "League of Legends", 7834, new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero)),
                LiveStatus.Offline("3"),
            ],
            status);
    }

    [Fact]
    public async Task LeereKategorieUndTitelWerdenNull()
    {
        var (helix, _) = Client(_ => FalscherHttpHandler.Json("""{"data":[{"user_id":"1","type":"live","title":"","game_name":"","viewer_count":1}]}"""));

        var status = Assert.Single(await helix.LiveStatusAsync(["1"], Ct));

        Assert.Null(status.Titel);
        Assert.Null(status.Kategorie);
        Assert.Null(status.LiveSeit);
    }

    [Fact]
    public async Task GefolgteKanaeleUeberAlleSeiten()
    {
        var (helix, handler) = Client(anfrage => anfrage.Parameter("after").Count == 0
            ? FalscherHttpHandler.Json("""{"total":3,"data":[{"broadcaster_id":"1","broadcaster_login":"eins","broadcaster_name":"Eins","followed_at":"2022-05-24T22:22:08Z"},{"broadcaster_id":"2","broadcaster_login":"zwei","broadcaster_name":"","followed_at":"2022-05-24T22:22:08Z"}],"pagination":{"cursor":"eyJiIjpudWxsLCJhIjp7Ik9mZnNldCI6NX19"}}""")
            : FalscherHttpHandler.Json("""{"total":3,"data":[{"broadcaster_id":"3","broadcaster_login":"drei","broadcaster_name":"Drei","followed_at":"2022-05-24T22:22:08Z"}],"pagination":{}}"""));

        var kanaele = await helix.GefolgteKanaeleAsync(Ct);

        Assert.Equal([new Kanal("1", "eins", "Eins"), new Kanal("2", "zwei", "zwei"), new Kanal("3", "drei", "Drei")], kanaele);
        Assert.Equal(2, handler.Anfragen.Count);
        Assert.Equal(["1000"], handler.Anfragen[0].Parameter("user_id"));
        Assert.Equal(["100"], handler.Anfragen[0].Parameter("first"));
        Assert.Equal(["eyJiIjpudWxsLCJhIjp7Ik9mZnNldCI6NX19"], handler.Anfragen[1].Parameter("after"));
    }

    [Fact]
    public async Task WiederholterCursorBeendetDasBlaettern()
    {
        var (helix, handler) = Client(_ => FalscherHttpHandler.Json("""{"data":[{"broadcaster_id":"1","broadcaster_login":"eins"}],"pagination":{"cursor":"immer-gleich"}}"""));

        await helix.GefolgteKanaeleAsync(Ct);

        Assert.Equal(2, handler.Anfragen.Count);
    }

    [Fact]
    public async Task BadgesDesKanals()
    {
        var (helix, handler) = Client(_ => FalscherHttpHandler.Json("""
            {"data":[{"set_id":"bits","versions":[{"id":"1","image_url_1x":"https://static-cdn.jtvnw.net/badges/v1/743a0f3b-84b3-450b-96a0-503d7f4a9764/1","image_url_2x":"https://static-cdn.jtvnw.net/badges/v1/743a0f3b-84b3-450b-96a0-503d7f4a9764/2","image_url_4x":"https://static-cdn.jtvnw.net/badges/v1/743a0f3b-84b3-450b-96a0-503d7f4a9764/3","title":"cheer 1","description":"cheer 1","click_action":"visit_url","click_url":"https://bits.twitch.tv"},{"id":"kaputt","image_url_1x":"","title":"x"}]}]}
            """));

        var saetze = await helix.KanalBadgesAsync("135093069", Ct);

        Assert.Equal(["135093069"], handler.Anfragen.Single().Parameter("broadcaster_id"));
        var satz = Assert.Single(saetze);
        Assert.Equal("bits", satz.SatzId);
        var version = Assert.Single(satz.Versionen);
        Assert.Equal("cheer 1", version.Titel);
        Assert.Equal(new Uri("https://static-cdn.jtvnw.net/badges/v1/743a0f3b-84b3-450b-96a0-503d7f4a9764/3"), version.Bild4x);
    }

    [Fact]
    public async Task NutzerEmotesMitTwitchCdnUndAnimiertAusFormat()
    {
        var (helix, handler) = Client(anfrage => anfrage.Parameter("after").Count == 0
            ? FalscherHttpHandler.Json("""
                {"data":[{"emote_set_id":"","emote_type":"hypetrain","format":["static"],"id":"304420818","name":"HypeLol","owner_id":"477339272","scale":["1.0","2.0","3.0"],"theme_mode":["light","dark"]},
                         {"emote_set_id":"1","emote_type":"subscriptions","format":["static","animated"],"id":"emotesv2_abc","name":"Tanz","owner_id":"1","scale":["1.0"],"theme_mode":["dark"]}],
                 "template":"https://static-cdn.jtvnw.net/emoticons/v2/{{id}}/{{format}}/{{theme_mode}}/{{scale}}","pagination":{"cursor":"weiter"}}
                """)
            : FalscherHttpHandler.Json("""{"data":[{"id":"304420818","name":"HypeLol","format":["static"]}],"pagination":{}}"""));

        var emotes = await helix.NutzerEmotesAsync("777", Ct);

        Assert.Equal(["1000"], handler.Anfragen[0].Parameter("user_id"));
        Assert.Equal(["777"], handler.Anfragen[0].Parameter("broadcaster_id"));
        Assert.Equal(2, emotes.Count);
        Assert.Equal(new Uri("https://static-cdn.jtvnw.net/emoticons/v2/304420818/default/dark/1.0"), emotes[0].Bild1x);
        Assert.Equal(new Uri("https://static-cdn.jtvnw.net/emoticons/v2/304420818/default/dark/2.0"), emotes[0].Bild2x);
        Assert.Equal(new Uri("https://static-cdn.jtvnw.net/emoticons/v2/304420818/default/dark/3.0"), emotes[0].Bild4x);
        Assert.False(emotes[0].Animiert);
        Assert.True(emotes[1].Animiert);
        Assert.All(emotes, e => Assert.Equal(EmoteQuelle.Twitch, e.Quelle));
    }

    [Fact]
    public async Task NutzerEmotesOhneKanal()
    {
        var (helix, handler) = Client(_ => FalscherHttpHandler.Json("""{"data":[]}"""));

        await helix.NutzerEmotesAsync(null, Ct);

        Assert.Empty(handler.Anfragen.Single().Parameter("broadcaster_id"));
    }

    [Fact]
    public async Task FluesternSendetJsonAnHelix()
    {
        var (helix, handler) = Client(_ => FalscherHttpHandler.Leer(HttpStatusCode.NoContent));

        await helix.FluesternAsync("456", "hallo \"du\"", Ct);

        var anfrage = handler.Anfragen.Single();
        Assert.Equal(HttpMethod.Post, anfrage.Methode);
        Assert.Equal("/helix/whispers", anfrage.Pfad);
        Assert.Equal(["1000"], anfrage.Parameter("from_user_id"));
        Assert.Equal(["456"], anfrage.Parameter("to_user_id"));
        Assert.Equal("hallo \"du\"", JsonDocument.Parse(anfrage.Koerper).RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task EventSubAbonnementFuerWebSocketSitzung()
    {
        var (helix, handler) = Client(_ => FalscherHttpHandler.Json("""{"data":[{"id":"x","status":"enabled"}],"total":1}""", HttpStatusCode.Accepted));

        await helix.EventSubAbonnierenAsync("user.whisper.message", "1", new Dictionary<string, string> { ["user_id"] = "1000" }, "AQoQexAWVYKSTIu4ec_2VAxyuhAB", Ct);

        var anfrage = handler.Anfragen.Single();
        Assert.Equal("https://api.twitch.tv/helix/eventsub/subscriptions", anfrage.Adresse.ToString());
        var koerper = JsonDocument.Parse(anfrage.Koerper).RootElement;
        Assert.Equal("user.whisper.message", koerper.GetProperty("type").GetString());
        Assert.Equal("1", koerper.GetProperty("version").GetString());
        Assert.Equal("1000", koerper.GetProperty("condition").GetProperty("user_id").GetString());
        Assert.Equal("websocket", koerper.GetProperty("transport").GetProperty("method").GetString());
        Assert.Equal("AQoQexAWVYKSTIu4ec_2VAxyuhAB", koerper.GetProperty("transport").GetProperty("session_id").GetString());
    }

    [Fact]
    public async Task BestehendesAbonnementIstKeinFehler()
    {
        var (helix, _) = Client(_ => FalscherHttpHandler.Json("""{"status":409,"message":"subscription already exists"}""", HttpStatusCode.Conflict));

        await helix.EventSubAbonnierenAsync("user.whisper.message", "1", new Dictionary<string, string> { ["user_id"] = "1000" }, "s", Ct);
    }

    [Fact]
    public async Task BeiRatenlimitWirdBisZumResetGewartet()
    {
        var aufrufe = 0;
        var (helix, handler) = Client(_ =>
        {
            if (++aufrufe > 1)
                return FalscherHttpHandler.Json("""{"data":[]}""");
            var antwort = FalscherHttpHandler.Json("""{"status":429,"message":"Too Many Requests"}""", HttpStatusCode.TooManyRequests);
            antwort.Headers.Add("Ratelimit-Reset", TestWerte.Start.AddSeconds(5).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
            return antwort;
        });

        var abfrage = helix.GlobaleBadgesAsync(Ct);
        await Warten.BisAsync(() => handler.Anfragen.Count == 1);
        _zeit.Advance(TimeSpan.FromSeconds(4));
        await Warten.KurzAsync();
        Assert.Single(handler.Anfragen);

        await Warten.BisAsync(() => abfrage.IsCompleted, () => _zeit.Advance(TimeSpan.FromSeconds(1)));
        await abfrage;
        Assert.Equal(2, handler.Anfragen.Count);
    }

    [Fact]
    public async Task ZuLangesRatenlimitWirdNichtAbgewartet()
    {
        var (helix, handler) = Client(_ =>
        {
            var antwort = FalscherHttpHandler.Json("""{"status":429,"message":"Too Many Requests"}""", HttpStatusCode.TooManyRequests);
            antwort.Headers.Add("Ratelimit-Reset", TestWerte.Start.AddHours(1).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
            return antwort;
        });

        var fehler = await Assert.ThrowsAsync<HelixFehler>(() => helix.GlobaleBadgesAsync(Ct));

        Assert.Equal(429, fehler.StatusCode);
        Assert.Single(handler.Anfragen);
    }

    [Fact]
    public async Task RatenlimitWirdHoechstensDreimalWiederholt()
    {
        var (helix, handler) = Client(_ => FalscherHttpHandler.Leer(HttpStatusCode.TooManyRequests));

        var abfrage = helix.GlobaleBadgesAsync(Ct);
        await Warten.BisAsync(() => abfrage.IsCompleted, () => _zeit.Advance(TimeSpan.FromSeconds(1)));

        var fehler = await Assert.ThrowsAsync<HelixFehler>(() => abfrage);
        Assert.Equal(429, fehler.StatusCode);
        Assert.Equal(1 + HelixClient.HoechsteRatenlimitVersuche, handler.Anfragen.Count);
    }

    [Fact]
    public async Task Bei401WirdDasTokenEinmalErneuertUndWiederholt()
    {
        var (helix, handler) = Client(anfrage => anfrage.Autorisierung == "Bearer zugriff-1"
            ? FalscherHttpHandler.Json("""{"error":"Unauthorized","status":401,"message":"Invalid OAuth token"}""", HttpStatusCode.Unauthorized)
            : FalscherHttpHandler.Json("""{"data":[]}"""));

        await helix.GlobaleBadgesAsync(Ct);

        Assert.Equal(["Bearer zugriff-1", "Bearer neu-zugriff-1"], handler.Anfragen.Select(a => a.Autorisierung));
        await _anmeldung.Received(1).ErneuernNachAblehnungAsync("zugriff-1", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ZweiteAblehnungIstHelixFehler()
    {
        var (helix, handler) = Client(_ => FalscherHttpHandler.Json("""{"error":"Unauthorized","status":401,"message":"Missing scope: user:read:follows"}""", HttpStatusCode.Unauthorized));

        var fehler = await Assert.ThrowsAsync<HelixFehler>(() => helix.GefolgteKanaeleAsync(Ct));

        Assert.Equal(401, fehler.StatusCode);
        Assert.Contains("Missing scope", fehler.Message, StringComparison.Ordinal);
        Assert.Equal(2, handler.Anfragen.Count);
    }

    [Fact]
    public async Task ScheiterndeErneuerungIstAnmeldefehler()
    {
        _anmeldung.ErneuernNachAblehnungAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<string>(_ => throw new TwitchAnmeldeFehler("abgelaufen"));
        var (helix, _) = Client(_ => FalscherHttpHandler.Leer(HttpStatusCode.Unauthorized));

        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => helix.GlobaleBadgesAsync(Ct));
    }

    [Fact]
    public async Task Bei503WirdEinmalWiederholt()
    {
        var (helix, handler) = Client(_ => FalscherHttpHandler.Leer(HttpStatusCode.ServiceUnavailable));

        var abfrage = helix.GlobaleBadgesAsync(Ct);
        await Warten.BisAsync(() => abfrage.IsCompleted, () => _zeit.Advance(TimeSpan.FromSeconds(1)));

        Assert.Equal(503, (await Assert.ThrowsAsync<HelixFehler>(() => abfrage)).StatusCode);
        Assert.Equal(2, handler.Anfragen.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "ungültig")]
    [InlineData(HttpStatusCode.Forbidden, "nicht")]
    [InlineData(HttpStatusCode.NotFound, "kennt")]
    [InlineData(HttpStatusCode.InternalServerError, "Serverfehler")]
    public async Task FehlerHabenDeutscheMeldungUndStatus(HttpStatusCode status, string teil)
    {
        var (helix, _) = Client(_ => FalscherHttpHandler.Json($$"""{"error":"x","status":{{(int)status}},"message":"Original von Twitch"}""", status));

        var fehler = await Assert.ThrowsAsync<HelixFehler>(() => helix.KanalBadgesAsync("1", Ct));

        Assert.Equal((int)status, fehler.StatusCode);
        Assert.Contains(teil, fehler.Message, StringComparison.Ordinal);
        Assert.Contains("Original von Twitch", fehler.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NetzfehlerIstHelixFehlerMitStatusNull()
    {
        var (helix, _) = Client(_ => throw new HttpRequestException("kein Netz"));

        var fehler = await Assert.ThrowsAsync<HelixFehler>(() => helix.GlobaleBadgesAsync(Ct));

        Assert.Equal(0, fehler.StatusCode);
        Assert.IsType<HttpRequestException>(fehler.InnerException);
    }

    [Fact]
    public async Task UnlesbareAntwortIstHelixFehler()
    {
        var (helix, _) = Client(_ => FalscherHttpHandler.Json("<html>"));

        await Assert.ThrowsAsync<HelixFehler>(() => helix.GlobaleBadgesAsync(Ct));
    }

    [Fact]
    public async Task AbbruchWirdDurchgereicht()
    {
        var (helix, handler) = Client(_ => FalscherHttpHandler.Json("""{"data":[]}"""));
        var freigabe = new TaskCompletionSource();
        handler.VorDerAntwort = () => freigabe.Task;
        using var abbruch = new CancellationTokenSource();

        var abfrage = helix.GlobaleBadgesAsync(abbruch.Token);
        await Warten.BisAsync(() => handler.Anfragen.Count == 1);
        await abbruch.CancelAsync();
        freigabe.SetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abfrage);
    }

    [Fact]
    public async Task OhneAnmeldungAnmeldefehler()
    {
        var anmeldung = Substitute.For<ITwitchAnmeldung>();
        anmeldung.GueltigesTokenAsync(Arg.Any<CancellationToken>()).Returns<string>(_ => throw new TwitchAnmeldeFehler("Nicht angemeldet."));
        var handler = new FalscherHttpHandler(_ => FalscherHttpHandler.Json("""{"data":[]}"""));
        var helix = new HelixClient(handler.AlsFabrik(), anmeldung, TestWerte.Einstellungen(), _zeit, NullLogger<HelixClient>.Instance);

        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => helix.GlobaleBadgesAsync(Ct));
        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => helix.GefolgteKanaeleAsync(Ct));
    }

    private (HelixClient Helix, FalscherHttpHandler Handler) Client(Func<AufgezeichneteAnfrage, HttpResponseMessage> antworten)
    {
        var handler = new FalscherHttpHandler(antworten);
        return (new HelixClient(handler.AlsFabrik(), _anmeldung, TestWerte.Einstellungen(), _zeit, NullLogger<HelixClient>.Instance), handler);
    }

    private static string NutzerSeite(IEnumerable<string> logins) =>
        JsonSerializer.Serialize(new
        {
            data = logins.Select(login => new Dictionary<string, object>
            {
                ["id"] = "id-" + login,
                ["login"] = login,
                ["display_name"] = char.ToUpperInvariant(login[0]) + login[1..],
                ["type"] = "",
                ["broadcaster_type"] = "partner",
                ["description"] = "",
                ["profile_image_url"] = "https://static-cdn.jtvnw.net/bild.png",
                ["created_at"] = "2016-12-14T20:32:28Z",
            }),
        });
}
