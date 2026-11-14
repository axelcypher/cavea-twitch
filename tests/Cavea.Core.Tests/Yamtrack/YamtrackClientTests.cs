using System.Net;
using System.Text.Json;
using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Yamtrack;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Cavea.Core.Tests.Yamtrack;

public sealed class YamtrackClientTests
{
    private const string Token = "geheimes-token";
    private static readonly Uri Adresse = YamtrackAdresse.Lesen("https://yamtrack.test/unterpfad")!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Scrobble_sendet_den_Vertrag_als_JSON_mit_Bearer_Token()
    {
        var (client, handler) = Client(_ => FalscherHttpHandler.Json("""{"status":"tracked","undo":"u","state":{}}"""));
        var bericht = new ScrobbleBericht(
            "cavea-3f2c", "71092938", "xqc", "xQc", "https://static-cdn.jtvnw.net/bild-300x300.png", 42,
            new DateTimeOffset(2026, 11, 14, 19, 0, 0, TimeSpan.FromHours(1)),
            new DateTimeOffset(2026, 11, 14, 18, 42, 0, 123, TimeSpan.Zero),
            "509658", "Just Chatting", "40000000000", "Titel");

        await client.ScrobbelnAsync(Adresse, Token, bericht, Ct);

        var anfrage = handler.Anfragen.Single();
        Assert.Equal(HttpMethod.Post, anfrage.Methode);
        Assert.Equal("https://yamtrack.test/unterpfad/api/tracker/v1/scrobble", anfrage.Adresse.AbsoluteUri);
        Assert.Equal($"Bearer {Token}", anfrage.Autorisierung);

        using var json = JsonDocument.Parse(anfrage.Koerper);
        var wurzel = json.RootElement;
        Assert.Equal(
            ["media_type", "source", "media_id", "session_id", "minutes", "started_at", "ended_at", "client", "platform", "channel", "category", "stream"],
            wurzel.EnumerateObject().Select(p => p.Name));
        Assert.Equal("twitch", wurzel.GetProperty("media_type").GetString());
        Assert.Equal("twitch", wurzel.GetProperty("source").GetString());
        Assert.Equal("71092938", wurzel.GetProperty("media_id").GetString());
        Assert.Equal("cavea-3f2c", wurzel.GetProperty("session_id").GetString());
        Assert.Equal(JsonValueKind.Number, wurzel.GetProperty("minutes").ValueKind);
        Assert.Equal(42, wurzel.GetProperty("minutes").GetInt32());
        Assert.Equal("2026-11-14T18:00:00+00:00", wurzel.GetProperty("started_at").GetString());
        Assert.Equal("2026-11-14T18:42:00+00:00", wurzel.GetProperty("ended_at").GetString());
        Assert.Equal("cavea", wurzel.GetProperty("client").GetString());
        Assert.Equal("Cavea", wurzel.GetProperty("platform").GetString());
        var kanal = wurzel.GetProperty("channel");
        Assert.Equal(("xqc", "xQc", "https://static-cdn.jtvnw.net/bild-300x300.png"),
            (kanal.GetProperty("login").GetString(), kanal.GetProperty("display_name").GetString(), kanal.GetProperty("image").GetString()));
        Assert.Equal(("509658", "Just Chatting"),
            (wurzel.GetProperty("category").GetProperty("id").GetString(), wurzel.GetProperty("category").GetProperty("name").GetString()));
        Assert.Equal(("40000000000", "Titel"),
            (wurzel.GetProperty("stream").GetProperty("id").GetString(), wurzel.GetProperty("stream").GetProperty("title").GetString()));
    }

    [Fact]
    public async Task Fehlende_Angaben_fehlen_im_JSON_statt_null_zu_sein()
    {
        var (client, handler) = Client(_ => FalscherHttpHandler.Json("{}"));
        var bericht = new ScrobbleBericht("s", "1", "eins", "Eins", null, 1, TestWerte.Start, TestWerte.Start, null, null, null, null);

        await client.ScrobbelnAsync(Adresse, Token, bericht, Ct);

        using var json = JsonDocument.Parse(handler.Anfragen.Single().Koerper);
        Assert.False(json.RootElement.TryGetProperty("category", out _));
        Assert.False(json.RootElement.TryGetProperty("stream", out _));
        Assert.Equal(["login", "display_name"], json.RootElement.GetProperty("channel").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task Me_liefert_Nutzer_und_Scrobble_Typen()
    {
        var (client, handler) = Client(_ => FalscherHttpHandler.Json(
            """{"api_version":3,"username":"ich","enabled_media_types":["game"],"scrobble_types":["movie","game","twitch"],"anime_enabled":true}"""));

        var konto = await client.KontoAbfragenAsync(Adresse, Token, Ct);

        Assert.Equal("https://yamtrack.test/unterpfad/api/tracker/v1/me", handler.Anfragen.Single().Adresse.AbsoluteUri);
        Assert.Equal(HttpMethod.Get, handler.Anfragen.Single().Methode);
        Assert.Equal(("ich", 3), (konto.Nutzername, konto.ApiVersion));
        Assert.True(konto.TwitchAktiv);
    }

    [Fact]
    public async Task Me_ohne_Twitch_ist_nicht_aktiv()
    {
        var (client, _) = Client(_ => FalscherHttpHandler.Json("""{"api_version":3,"username":"ich","scrobble_types":["game"]}"""));

        Assert.False((await client.KontoAbfragenAsync(Adresse, Token, Ct)).TwitchAktiv);
    }

    [Fact]
    public async Task Keine_Yamtrack_Antwort_ist_ein_Konfigurationsfehler()
    {
        var (client, _) = Client(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>Login</html>") });

        var fehler = await Assert.ThrowsAsync<YamtrackFehler>(() => client.KontoAbfragenAsync(Adresse, Token, Ct));

        Assert.Equal(YamtrackFehlerArt.Konfiguration, fehler.Art);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":"invalid_token"}""", YamtrackFehlerArt.TokenUngueltig)]
    [InlineData(HttpStatusCode.Forbidden, """{"error":"media_type_disabled","detail":"twitch is turned off"}""", YamtrackFehlerArt.TwitchDeaktiviert)]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"session_conflict","detail":"x"}""", YamtrackFehlerArt.Abgelehnt)]
    [InlineData(HttpStatusCode.NotFound, "nicht gefunden", YamtrackFehlerArt.Konfiguration)]
    [InlineData(HttpStatusCode.MethodNotAllowed, """{"error":"method_not_allowed"}""", YamtrackFehlerArt.Konfiguration)]
    [InlineData(HttpStatusCode.TooManyRequests, "", YamtrackFehlerArt.Voruebergehend)]
    [InlineData(HttpStatusCode.BadGateway, "<html>", YamtrackFehlerArt.Voruebergehend)]
    public async Task Fehlerantworten_werden_eingeordnet(HttpStatusCode status, string koerper, YamtrackFehlerArt art)
    {
        var (client, _) = Client(_ => new HttpResponseMessage(status) { Content = new StringContent(koerper) });

        var fehler = await Assert.ThrowsAsync<YamtrackFehler>(() => client.ScrobbelnAsync(Adresse, Token, ScrobbleWarteschlangeTests.Bericht("s1", 1), Ct));

        Assert.Equal(art, fehler.Art);
        Assert.Equal((int)status, fehler.StatusCode);
        Assert.DoesNotContain(Token, fehler.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fehlercode_steht_im_Fehler()
    {
        var (client, _) = Client(_ => FalscherHttpHandler.Json("""{"error":"session_conflict"}""", HttpStatusCode.BadRequest));

        var fehler = await Assert.ThrowsAsync<YamtrackFehler>(() => client.ScrobbelnAsync(Adresse, Token, ScrobbleWarteschlangeTests.Bericht("s1", 1), Ct));

        Assert.Equal("session_conflict", fehler.Code);
    }

    [Fact]
    public async Task Netzfehler_ist_voruebergehend()
    {
        var (client, _) = Client(_ => throw new HttpRequestException("weg"));

        var fehler = await Assert.ThrowsAsync<YamtrackFehler>(() => client.ScrobbelnAsync(Adresse, Token, ScrobbleWarteschlangeTests.Bericht("s1", 1), Ct));

        Assert.Equal((YamtrackFehlerArt.Voruebergehend, 0), (fehler.Art, fehler.StatusCode));
    }

    [Theory]
    [InlineData("https://yamtrack.test", "https://yamtrack.test/api/tracker/v1/me")]
    [InlineData("  yamtrack.test/  ", "https://yamtrack.test/api/tracker/v1/me")]
    [InlineData("http://192.168.1.5:8000/yt", "http://192.168.1.5:8000/yt/api/tracker/v1/me")]
    public void Adresse_wird_normalisiert(string eingabe, string erwartet)
    {
        var basis = YamtrackAdresse.Lesen(eingabe);

        Assert.NotNull(basis);
        Assert.Equal(erwartet, YamtrackAdresse.Endpunkt(basis, "me").AbsoluteUri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ftp://yamtrack.test")]
    [InlineData("https://yamtrack.test/?a=b")]
    [InlineData("https://")]
    public void Ungueltige_Adressen_werden_abgelehnt(string? eingabe) => Assert.Null(YamtrackAdresse.Lesen(eingabe));

    private static (YamtrackClient Client, FalscherHttpHandler Handler) Client(Func<AufgezeichneteAnfrage, HttpResponseMessage> antworten)
    {
        var handler = new FalscherHttpHandler(antworten);
        return (new YamtrackClient(handler.AlsFabrik(), NullLogger<YamtrackClient>.Instance), handler);
    }
}
