using System.Net;
using Cavea.Core.Emotes;
using Cavea.Core.Tests.Testdaten.Twitch;
using Cavea.Core.Tests.Hilfen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Cavea.Core.Tests.Emotes;

public sealed class EmoteAnbieterTests
{
    private readonly FakeTimeProvider _zeit = new(TestWerte.Start);

    [Fact]
    public async Task SiebenTv_global_waehlt_Png_und_Gif_und_erkennt_Nullbreite()
    {
        var (anbieter, handler, _) = SiebenTv(_ => FalscherHttpHandler.Json(AnbieterAntworten.SiebenTvGlobal));

        var emotes = await anbieter.GlobaleAsync(TestContext.Current.CancellationToken);

        Assert.Equal("https://7tv.io/v3/emote-sets/global", handler.Anfragen.Single().Adresse.ToString());
        Assert.Equal(["reckH", "PepePls", "PETPET"], emotes.Select(e => e.Name));
        Assert.All(emotes, e => Assert.Equal(EmoteQuelle.SiebenTv, e.Quelle));

        var statisch = emotes[0];
        Assert.False(statisch.Animiert);
        Assert.False(statisch.Nullbreite);
        Assert.Equal(new Uri("https://cdn.7tv.app/emote/01FGH8NE3800064MEQW00DNBNG/1x.png"), statisch.Bild1x);
        Assert.Equal(new Uri("https://cdn.7tv.app/emote/01FGH8NE3800064MEQW00DNBNG/2x.png"), statisch.Bild2x);
        Assert.Equal(new Uri("https://cdn.7tv.app/emote/01FGH8NE3800064MEQW00DNBNG/4x.png"), statisch.Bild4x);

        var animiert = emotes[1];
        Assert.True(animiert.Animiert);
        Assert.Equal(new Uri("https://cdn.7tv.app/emote/01GCMQJGB0000D8ZK13J8KVCDX/1x.gif"), animiert.Bild1x);
        Assert.Equal(new Uri("https://cdn.7tv.app/emote/01GCMQJGB0000D8ZK13J8KVCDX/4x.gif"), animiert.Bild4x);

        Assert.True(emotes[2].Nullbreite);
        Assert.All(emotes, e => Assert.False(e.Modifikator));
    }

    [Fact]
    public async Task SiebenTv_Kanal_ueber_Twitch_Id()
    {
        var (anbieter, handler, _) = SiebenTv(_ => FalscherHttpHandler.Json(AnbieterAntworten.SiebenTvNutzer));

        var emotes = await anbieter.KanalAsync("71092938", TestContext.Current.CancellationToken);

        Assert.Equal("https://7tv.io/v3/users/twitch/71092938", handler.Anfragen.Single().Adresse.ToString());
        Assert.Equal(["Thinking", "GAMBA", "notL"], emotes.Select(e => e.Name));
        Assert.Equal([false, true, true], emotes.Select(e => e.Animiert));
        Assert.Equal([false, false, true], emotes.Select(e => e.Nullbreite));
    }

    [Fact]
    public async Task SiebenTv_ohne_Emote_Satz_ist_leer()
    {
        var (anbieter, _, _) = SiebenTv(_ => FalscherHttpHandler.Json("""{"id":"1","platform":"TWITCH","emote_set":null}"""));

        Assert.Empty(await anbieter.KanalAsync("1", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SiebenTv_ueberspringt_Emotes_ohne_passendes_Format()
    {
        const string json = """
            {"emotes":[{"id":"a","name":"NurWebp","flags":0,"data":{"id":"a","animated":true,"flags":0,
              "host":{"url":"//cdn.7tv.app/emote/a","files":[{"name":"1x.webp","format":"WEBP"},{"name":"1x.avif","format":"AVIF"}]}}}]}
            """;
        var (anbieter, _, _) = SiebenTv(_ => FalscherHttpHandler.Json(json));

        Assert.Empty(await anbieter.GlobaleAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Bttv_global_mit_animierten_und_Modifiern()
    {
        var (anbieter, handler, _) = Bttv(_ => FalscherHttpHandler.Json(AnbieterAntworten.BttvGlobal));

        var emotes = await anbieter.GlobaleAsync(TestContext.Current.CancellationToken);

        Assert.Equal("https://api.betterttv.net/3/cached/emotes/global", handler.Anfragen.Single().Adresse.ToString());
        Assert.Equal([":tf:", "CiGrip", "SourPls", "c!"], emotes.Select(e => e.Name));
        Assert.Equal(new Uri("https://cdn.betterttv.net/emote/54fa8f1401e468494b85b537/1x.png"), emotes[0].Bild1x);
        Assert.Equal(new Uri("https://cdn.betterttv.net/emote/54fa8f1401e468494b85b537/3x.png"), emotes[0].Bild4x);
        Assert.True(emotes[2].Animiert);
        Assert.Equal(new Uri("https://cdn.betterttv.net/emote/566ca38765dbbdab32ec0560/2x.gif"), emotes[2].Bild2x);
        Assert.True(emotes[3].Modifikator);
        Assert.False(emotes[3].Nullbreite);
    }

    [Fact]
    public async Task Bttv_Kanal_vereint_Kanal_und_geteilte_Emotes()
    {
        var (anbieter, handler, _) = Bttv(_ => FalscherHttpHandler.Json(AnbieterAntworten.BttvKanal));

        var emotes = await anbieter.KanalAsync("22484632", TestContext.Current.CancellationToken);

        Assert.Equal("https://api.betterttv.net/3/cached/users/twitch/22484632", handler.Anfragen.Single().Adresse.ToString());
        Assert.Equal(["forsenBlunder", "forsenBucket", "RebeccaBlack", "RareParrot"], emotes.Select(e => e.Name));
        Assert.Equal(new Uri("https://cdn.betterttv.net/emote/55a24e1294dd94001ee86b39/1x.gif"), emotes[3].Bild1x);
    }

    [Fact]
    public void Bttv_Overlay_Emotes_sind_Nullbreite()
    {
        var emotes = BttvAnbieter.Umwandeln(
        [
            new BttvEmoteDaten { Id = "1", Code = "SantaHat" },
            new BttvEmoteDaten { Id = "2", Code = "santahat" },
        ]);

        Assert.True(emotes[0].Nullbreite);
        Assert.False(emotes[1].Nullbreite);
    }

    [Fact]
    public async Task Ffz_global_nur_aus_Standard_Saetzen()
    {
        var (anbieter, handler, _) = Ffz(_ => FalscherHttpHandler.Json(AnbieterAntworten.FfzGlobal));

        var emotes = await anbieter.GlobaleAsync(TestContext.Current.CancellationToken);

        Assert.Equal("https://api.frankerfacez.com/v1/set/global", handler.Anfragen.Single().Adresse.ToString());
        Assert.Equal(["ZrehplaR", "YooHoo", "ffzW"], emotes.Select(e => e.Name));
        Assert.Equal("9", emotes[0].Id);
        Assert.Equal(new Uri("https://cdn.frankerfacez.com/emote/9/1"), emotes[0].Bild1x);
        Assert.Equal(new Uri("https://cdn.frankerfacez.com/emote/9/4"), emotes[0].Bild4x);

        // ffzW ist ein verborgener Effekt-Modifier, keine Überlagerung.
        Assert.True(emotes[2].Modifikator);
        Assert.False(emotes[2].Nullbreite);
    }

    [Fact]
    public async Task Ffz_Raum_mit_animierten_als_Gif()
    {
        var (anbieter, handler, _) = Ffz(_ => FalscherHttpHandler.Json(AnbieterAntworten.FfzRaum));

        var emotes = await anbieter.KanalAsync("1142771286", TestContext.Current.CancellationToken);

        Assert.Equal("https://api.frankerfacez.com/v1/room/id/1142771286", handler.Anfragen.Single().Adresse.ToString());
        Assert.Equal(["OMEGALUL", "BOOBA", "Jamming"], emotes.Select(e => e.Name));
        Assert.False(emotes[0].Animiert);
        Assert.Equal(new Uri("https://cdn.frankerfacez.com/emote/128054/2"), emotes[0].Bild2x);
        Assert.True(emotes[1].Animiert);
        Assert.Equal(new Uri("https://cdn.frankerfacez.com/emote/720706/animated/1.gif"), emotes[1].Bild1x);
        Assert.Equal(new Uri("https://cdn.frankerfacez.com/emote/720706/animated/4.gif"), emotes[1].Bild4x);
    }

    [Fact]
    public void Ffz_Modifier_ohne_Verborgen_Flag_ist_Ueberlagerung_und_fehlende_Groessen_fallen_zurueck()
    {
        var emote = Assert.Single(FfzAnbieter.Umwandeln(
        [
            new FfzSatz
            {
                Emotes =
                [
                    new FfzEmoteDaten
                    {
                        Id = 5, Name = "Hut", Modifier = true, ModifierFlags = 0,
                        Bilder = new Dictionary<string, string?> { ["1"] = "//cdn.frankerfacez.com/emote/5/1", ["2"] = null },
                    },
                ],
            },
        ]));

        Assert.True(emote.Nullbreite);
        Assert.False(emote.Modifikator);
        Assert.Equal(new Uri("https://cdn.frankerfacez.com/emote/5/1"), emote.Bild2x);
        Assert.Equal(new Uri("https://cdn.frankerfacez.com/emote/5/1"), emote.Bild4x);
    }

    [Fact]
    public async Task Unbekannter_Kanal_ergibt_leere_Liste_ohne_Warnung()
    {
        var (anbieter, _, logger) = Bttv(_ => FalscherHttpHandler.Json("""{"message":"user not found"}""", HttpStatusCode.NotFound));

        Assert.Empty(await anbieter.KanalAsync("1", TestContext.Current.CancellationToken));
        Assert.DoesNotContain(logger.Eintraege, e => e.Stufe >= LogLevel.Warning);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    [InlineData(HttpStatusCode.OK, "kein json")]
    [InlineData(HttpStatusCode.OK, """{"emotes": 5}""")]
    public async Task Ausfall_ergibt_leere_Liste_und_Warnung(HttpStatusCode status, string koerper)
    {
        var (anbieter, _, logger) = SiebenTv(_ => FalscherHttpHandler.Json(koerper, status));

        Assert.Empty(await anbieter.GlobaleAsync(TestContext.Current.CancellationToken));
        Assert.Contains(logger.Eintraege, e => e.Stufe == LogLevel.Warning && e.Text.Contains("7TV", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Netzwerkfehler_ergibt_leere_Liste()
    {
        var (anbieter, _, logger) = Ffz(_ => throw new HttpRequestException("kein Netz"));

        Assert.Empty(await anbieter.KanalAsync("1", TestContext.Current.CancellationToken));
        Assert.Contains(logger.Eintraege, e => e.Stufe == LogLevel.Warning);
    }

    [Fact]
    public async Task Abbruch_wird_nicht_verschluckt()
    {
        var (anbieter, _, _) = Bttv(_ => FalscherHttpHandler.Json(AnbieterAntworten.BttvGlobal));
        using var abbruch = new CancellationTokenSource();
        await abbruch.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => anbieter.GlobaleAsync(abbruch.Token));
    }

    [Fact]
    public async Task Ergebnisse_bleiben_kurz_im_Cache()
    {
        var (anbieter, handler, _) = Bttv(_ => FalscherHttpHandler.Json(AnbieterAntworten.BttvKanal));
        var ct = TestContext.Current.CancellationToken;

        await anbieter.KanalAsync("22484632", ct);
        await anbieter.KanalAsync("22484632", ct);
        Assert.Single(handler.Anfragen);

        await anbieter.KanalAsync("1", ct);
        Assert.Equal(2, handler.Anfragen.Count);

        _zeit.Advance(EmoteAnbieterBasis.Cachedauer);
        await anbieter.KanalAsync("22484632", ct);
        Assert.Equal(3, handler.Anfragen.Count);
    }

    [Fact]
    public async Task Fehlschlaege_werden_nicht_zwischengespeichert()
    {
        var aufrufe = 0;
        var (anbieter, handler, _) = SiebenTv(_ => ++aufrufe == 1
            ? FalscherHttpHandler.Leer(HttpStatusCode.BadGateway)
            : FalscherHttpHandler.Json(AnbieterAntworten.SiebenTvGlobal));
        var ct = TestContext.Current.CancellationToken;

        Assert.Empty(await anbieter.GlobaleAsync(ct));
        Assert.Equal(3, (await anbieter.GlobaleAsync(ct)).Count);
        Assert.Equal(2, handler.Anfragen.Count);
    }

    private (SiebenTvAnbieter, FalscherHttpHandler, ListenLogger<SiebenTvAnbieter>) SiebenTv(Func<AufgezeichneteAnfrage, HttpResponseMessage> antworten)
    {
        var handler = new FalscherHttpHandler(antworten);
        var logger = new ListenLogger<SiebenTvAnbieter>();
        return (new SiebenTvAnbieter(handler.AlsFabrik(), _zeit, logger), handler, logger);
    }

    private (BttvAnbieter, FalscherHttpHandler, ListenLogger<BttvAnbieter>) Bttv(Func<AufgezeichneteAnfrage, HttpResponseMessage> antworten)
    {
        var handler = new FalscherHttpHandler(antworten);
        var logger = new ListenLogger<BttvAnbieter>();
        return (new BttvAnbieter(handler.AlsFabrik(), _zeit, logger), handler, logger);
    }

    private (FfzAnbieter, FalscherHttpHandler, ListenLogger<FfzAnbieter>) Ffz(Func<AufgezeichneteAnfrage, HttpResponseMessage> antworten)
    {
        var handler = new FalscherHttpHandler(antworten);
        var logger = new ListenLogger<FfzAnbieter>();
        return (new FfzAnbieter(handler.AlsFabrik(), _zeit, logger), handler, logger);
    }
}
