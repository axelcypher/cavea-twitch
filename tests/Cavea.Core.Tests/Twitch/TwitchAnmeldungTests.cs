using System.Net;
using Cavea.Core.Twitch;
using Cavea.Core.Tests.Twitch.Hilfen;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Cavea.Core.Tests.Twitch;

public sealed class TwitchAnmeldungTests : IAsyncDisposable
{
    private const string GeraeteAntwort = """
        {"device_code":"geraet-geheim","expires_in":1800,"interval":5,"user_code":"ABCDEFGH","verification_uri":"https://www.twitch.tv/activate?public=true&device-code=ABCDEFGH"}
        """;

    private const string NutzerAntwort = """
        {"data":[{"id":"1000","login":"ich","display_name":"Ich","type":"","broadcaster_type":"","description":"","created_at":"2016-12-14T20:32:28Z"}]}
        """;

    private readonly FakeTimeProvider _zeit = new(TestWerte.Start);
    private readonly SpeicherFake _speicher = new();
    private readonly ListenLogger<TwitchAnmeldung> _logger = new();
    private readonly Queue<Func<HttpResponseMessage>> _geraeteToken = new();
    private readonly List<DateTimeOffset> _geraeteAbfragen = [];
    private readonly FalscherHttpHandler _handler;
    private readonly TwitchAnmeldung _anmeldung;
    private int _ereignisse;
    private bool _widerrufScheitert;
    private bool _helixScheitert;

    public TwitchAnmeldungTests()
    {
        _handler = new FalscherHttpHandler(Beantworten);
        _anmeldung = new TwitchAnmeldung(_handler.AlsFabrik(), TestWerte.Einstellungen(), _speicher, _zeit, _logger);
        _anmeldung.ZugangGeaendert += (_, _) => Interlocked.Increment(ref _ereignisse);
    }

    private Func<HttpResponseMessage> Pruefung { get; set; } = () => PruefAntwort(TestWerte.ClientId);

    private Func<AufgezeichneteAnfrage, HttpResponseMessage> Erneuerung { get; set; } = anfrage =>
        FalscherHttpHandler.Json($$"""
            {"access_token":"zugriff-{{anfrage.Formular()["refresh_token"]}}","refresh_token":"aktualisierung-neu","expires_in":14400,"scope":["chat:read"],"token_type":"bearer"}
            """);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _anmeldung.DisposeAsync();

    [Fact]
    public async Task OhneClientIdKeineAnmeldung()
    {
        var anmeldung = new TwitchAnmeldung(_handler.AlsFabrik(), TestWerte.Einstellungen(clientId: " "), _speicher, _zeit, _logger);

        await Assert.ThrowsAsync<TwitchKonfigurationsFehler>(() => anmeldung.AnmeldungBeginnenAsync(Ct));
        Assert.Empty(_handler.Anfragen);
    }

    [Fact]
    public async Task AnmeldungBeginnenFordertGeraetecodeMitAllenBerechtigungenAn()
    {
        var geraet = await _anmeldung.AnmeldungBeginnenAsync(Ct);

        var anfrage = Assert.Single(_handler.Anfragen);
        Assert.Equal(HttpMethod.Post, anfrage.Methode);
        Assert.Equal("https://id.twitch.tv/oauth2/device", anfrage.Adresse.ToString());
        Assert.Equal(TestWerte.ClientId, anfrage.Formular()["client_id"]);
        Assert.Equal(string.Join(' ', TwitchBerechtigungen.Alle), anfrage.Formular()["scopes"]);
        Assert.Equal("ABCDEFGH", geraet.NutzerCode);
        Assert.Equal("geraet-geheim", geraet.GeraeteCode);
        Assert.Equal(new Uri("https://www.twitch.tv/activate?public=true&device-code=ABCDEFGH"), geraet.PruefAdresse);
        Assert.Equal(TestWerte.Start.AddMinutes(30), geraet.GueltigBis);
        Assert.Equal(TimeSpan.FromSeconds(5), geraet.Abfrageintervall);
        Assert.DoesNotContain("geraet-geheim", geraet.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task UngueltigeClientIdIstKonfigurationsfehler()
    {
        var handler = new FalscherHttpHandler(_ => FalscherHttpHandler.Json("""{"status":400,"message":"invalid client"}""", HttpStatusCode.BadRequest));
        var anmeldung = new TwitchAnmeldung(handler.AlsFabrik(), TestWerte.Einstellungen(), _speicher, _zeit, _logger);

        var fehler = await Assert.ThrowsAsync<TwitchKonfigurationsFehler>(() => anmeldung.AnmeldungBeginnenAsync(Ct));
        Assert.Contains("invalid client", fehler.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AbschliessenPolltMitIntervallVerlangsamtBeiSlowDownUndSpeichert()
    {
        _geraeteToken.Enqueue(() => OAuthFehler("authorization_pending"));
        _geraeteToken.Enqueue(() => OAuthFehler("slow_down"));
        _geraeteToken.Enqueue(() => FalscherHttpHandler.Json("""
            {"access_token":"zugriff-1","expires_in":14146,"refresh_token":"aktualisierung-1","scope":["chat:read","chat:edit"],"token_type":"bearer"}
            """));
        var geraet = await _anmeldung.AnmeldungBeginnenAsync(Ct);

        var abschluss = _anmeldung.AnmeldungAbschliessenAsync(geraet, Ct);
        await Warten.BisAsync(() => abschluss.IsCompleted, () => _zeit.Advance(TimeSpan.FromSeconds(1)));
        await abschluss;

        // 5 s Intervall, nach slow_down 5 s mehr. Die Testschleife stellt die Uhr in 1-s-Schritten vor, daher Spielraum nach oben.
        Assert.Equal(3, _geraeteAbfragen.Count);
        Assert.InRange((_geraeteAbfragen[0] - TestWerte.Start).TotalSeconds, 5, 7);
        Assert.InRange((_geraeteAbfragen[1] - _geraeteAbfragen[0]).TotalSeconds, 5, 7);
        Assert.InRange((_geraeteAbfragen[2] - _geraeteAbfragen[1]).TotalSeconds, 10, 12);
        var tokenAnfrage = _handler.Anfragen.First(a => a.Pfad == "/oauth2/token").Formular();
        Assert.Equal("urn:ietf:params:oauth:grant-type:device_code", tokenAnfrage["grant_type"]);
        Assert.Equal("geraet-geheim", tokenAnfrage["device_code"]);

        var helix = _handler.Anfragen.Single(a => a.Pfad == "/helix/users");
        Assert.Equal("Bearer zugriff-1", helix.Autorisierung);
        Assert.Equal(TestWerte.ClientId, helix.ClientId);

        Assert.Equal(AnmeldeZustand.Angemeldet, _anmeldung.Zustand);
        var zugang = _anmeldung.Zugang!;
        Assert.Equal(("1000", "ich", "Ich"), (zugang.NutzerId, zugang.Login, zugang.Anzeigename));
        Assert.Equal("aktualisierung-1", zugang.AktualisierungsToken);
        Assert.Equal(["chat:read", "chat:edit"], zugang.Berechtigungen);
        Assert.Same(zugang, _speicher.Inhalt);
        Assert.Equal(1, _ereignisse);
        TokensNichtProtokolliert();
    }

    [Fact]
    public async Task OhneHelixReichtDieTokenpruefungFuerDasProfil()
    {
        _helixScheitert = true;
        _geraeteToken.Enqueue(() => FalscherHttpHandler.Json("""{"access_token":"zugriff-1","expires_in":14146,"refresh_token":"aktualisierung-1","scope":["chat:read"]}"""));
        var geraet = await _anmeldung.AnmeldungBeginnenAsync(Ct);

        var abschluss = _anmeldung.AnmeldungAbschliessenAsync(geraet, Ct);
        await Warten.BisAsync(() => abschluss.IsCompleted, () => _zeit.Advance(TimeSpan.FromSeconds(1)));
        await abschluss;

        Assert.Equal(("1000", "ich", "ich"), (_anmeldung.Zugang!.NutzerId, _anmeldung.Zugang.Login, _anmeldung.Zugang.Anzeigename));
        Assert.Single(_handler.Anfragen, a => a.Pfad == "/oauth2/validate");
    }

    [Theory]
    [InlineData("access_denied")]
    [InlineData("invalid device code")]
    [InlineData("expired_token")]
    [InlineData("irgendwas anderes")]
    public async Task AbgelehnteOderAbgelaufeneCodesSindAnmeldefehler(string meldung)
    {
        _geraeteToken.Enqueue(() => OAuthFehler(meldung));
        var geraet = await _anmeldung.AnmeldungBeginnenAsync(Ct);

        var abschluss = _anmeldung.AnmeldungAbschliessenAsync(geraet, Ct);
        await Warten.BisAsync(() => abschluss.IsCompleted, () => _zeit.Advance(TimeSpan.FromSeconds(1)));

        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => abschluss);
        Assert.Equal(AnmeldeZustand.Abgemeldet, _anmeldung.Zustand);
        Assert.Null(_speicher.Inhalt);
    }

    [Fact]
    public async Task CodeLaeuftLokalAbWennNiemandFreigibt()
    {
        for (var i = 0; i < 400; i++)
            _geraeteToken.Enqueue(() => OAuthFehler("authorization_pending"));
        var geraet = await _anmeldung.AnmeldungBeginnenAsync(Ct);

        var abschluss = _anmeldung.AnmeldungAbschliessenAsync(geraet, Ct);
        await Warten.BisAsync(() => abschluss.IsCompleted, () => _zeit.Advance(TimeSpan.FromSeconds(30)));

        var fehler = await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => abschluss);
        Assert.Contains("abgelaufen", fehler.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NetzfehlerBeimPollenWerdenUebergangen()
    {
        _geraeteToken.Enqueue(() => throw new HttpRequestException("kurz weg"));
        _geraeteToken.Enqueue(() => FalscherHttpHandler.Leer(HttpStatusCode.BadGateway));
        _geraeteToken.Enqueue(() => FalscherHttpHandler.Json("""{"access_token":"zugriff-1","expires_in":14146,"refresh_token":"aktualisierung-1","scope":["chat:read"]}"""));
        var geraet = await _anmeldung.AnmeldungBeginnenAsync(Ct);

        var abschluss = _anmeldung.AnmeldungAbschliessenAsync(geraet, Ct);
        await Warten.BisAsync(() => abschluss.IsCompleted, () => _zeit.Advance(TimeSpan.FromSeconds(1)));
        await abschluss;

        Assert.Equal(AnmeldeZustand.Angemeldet, _anmeldung.Zustand);
    }

    [Fact]
    public async Task OhneZugangGibtEsKeinToken()
    {
        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => _anmeldung.GueltigesTokenAsync(Ct));
    }

    [Fact]
    public async Task WiederherstellenOhneGespeichertenZugang()
    {
        Assert.False(await _anmeldung.WiederherstellenAsync(Ct));
        Assert.Equal(AnmeldeZustand.Abgemeldet, _anmeldung.Zustand);
        Assert.Empty(_handler.Anfragen);
    }

    [Fact]
    public async Task WiederherstellenPrueftDasTokenBeiTwitch()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));

        Assert.True(await _anmeldung.WiederherstellenAsync(Ct));

        var pruefung = Assert.Single(_handler.Anfragen);
        Assert.Equal("https://id.twitch.tv/oauth2/validate", pruefung.Adresse.ToString());
        Assert.Equal("OAuth zugriff-1", pruefung.Autorisierung);
        Assert.Equal(AnmeldeZustand.Angemeldet, _anmeldung.Zustand);
        Assert.Equal(TestWerte.Start.AddSeconds(5520838), _anmeldung.Zugang!.LaeuftAb);
        Assert.Equal("zugriff-1", await _anmeldung.GueltigesTokenAsync(Ct));
        Assert.Equal(1, _ereignisse);
    }

    [Fact]
    public async Task WiederherstellenErneuertAbgelehntesTokenUndSpeichertSofort()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        Pruefung = () => FalscherHttpHandler.Json("""{"status":401,"message":"invalid access token"}""", HttpStatusCode.Unauthorized);

        Assert.True(await _anmeldung.WiederherstellenAsync(Ct));

        var erneuerung = _handler.Anfragen.Single(a => a.Pfad == "/oauth2/token").Formular();
        Assert.Equal("refresh_token", erneuerung["grant_type"]);
        Assert.Equal("aktualisierung-1", erneuerung["refresh_token"]);
        Assert.Equal(TestWerte.ClientId, erneuerung["client_id"]);
        Assert.False(erneuerung.ContainsKey("client_secret"));
        Assert.Equal("zugriff-aktualisierung-1", _anmeldung.Zugang!.ZugriffsToken);
        Assert.Equal("aktualisierung-neu", _speicher.Inhalt!.AktualisierungsToken);
        Assert.Equal(TestWerte.Start.AddSeconds(14400), _speicher.Inhalt.LaeuftAb);
        TokensNichtProtokolliert();
    }

    [Fact]
    public async Task ScheitertDieErneuerungIstDerZugangAbgelaufen()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        Pruefung = () => FalscherHttpHandler.Leer(HttpStatusCode.Unauthorized);
        Erneuerung = _ => FalscherHttpHandler.Json("""{"error":"Bad Request","status":400,"message":"Invalid refresh token"}""", HttpStatusCode.BadRequest);

        Assert.False(await _anmeldung.WiederherstellenAsync(Ct));

        Assert.Equal(AnmeldeZustand.Abgelaufen, _anmeldung.Zustand);
        Assert.Null(_anmeldung.Zugang);
        Assert.Null(_speicher.Inhalt);
        Assert.Equal(1, _ereignisse);
        var fehler = await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => _anmeldung.GueltigesTokenAsync(Ct));
        Assert.Contains("abgelaufen", fehler.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ZugangEinerAnderenAnwendungGiltAlsAbgelaufen()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        Pruefung = () => PruefAntwort("andere-client-id");

        Assert.False(await _anmeldung.WiederherstellenAsync(Ct));
        Assert.Equal(AnmeldeZustand.Abgelaufen, _anmeldung.Zustand);
    }

    [Fact]
    public async Task OhneNetzWirdDerGespeicherteZugangUebernommenUndSpaeterGeprueft()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        Pruefung = () => throw new HttpRequestException("offline");

        Assert.True(await _anmeldung.WiederherstellenAsync(Ct));
        Assert.Equal(AnmeldeZustand.Angemeldet, _anmeldung.Zustand);

        Pruefung = () => PruefAntwort(TestWerte.ClientId);
        await Warten.BisAsync(() => _handler.Anfragen.Count(a => a.Pfad == "/oauth2/validate") == 2, () => _zeit.Advance(TimeSpan.FromSeconds(10)));
        Assert.True(_zeit.GetUtcNow() - TestWerte.Start < TimeSpan.FromMinutes(2));
    }

    [Fact]
    public async Task TokenWirdKurzVorAblaufErneuertAberNurEinmalFuerParalleleAufrufe()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        Pruefung = () => PruefAntwort(TestWerte.ClientId, gueltigSekunden: 3600);
        await _anmeldung.WiederherstellenAsync(Ct);
        Assert.Equal("zugriff-1", await _anmeldung.GueltigesTokenAsync(Ct));
        _zeit.Advance(TimeSpan.FromMinutes(56));

        var freigabe = new TaskCompletionSource();
        _handler.VorDerAntwort = () => freigabe.Task;
        var aufrufe = Enumerable.Range(0, 5).Select(_ => _anmeldung.GueltigesTokenAsync(Ct)).ToList();
        await Warten.BisAsync(() => _handler.Anfragen.Any(a => a.Pfad == "/oauth2/token"));
        freigabe.SetResult();
        var tokens = await Task.WhenAll(aufrufe);

        Assert.All(tokens, t => Assert.Equal("zugriff-aktualisierung-1", t));
        Assert.Single(_handler.Anfragen, a => a.Pfad == "/oauth2/token");
    }

    [Fact]
    public async Task ErneuernNachAblehnungNurWennDasAbgelehnteTokenNochAktuellIst()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        await _anmeldung.WiederherstellenAsync(Ct);

        Assert.Equal("zugriff-aktualisierung-1", await _anmeldung.ErneuernNachAblehnungAsync("zugriff-1", Ct));
        Assert.Equal("zugriff-aktualisierung-1", await _anmeldung.ErneuernNachAblehnungAsync("zugriff-1", Ct));
        Assert.Single(_handler.Anfragen, a => a.Pfad == "/oauth2/token");

        Assert.Equal("zugriff-aktualisierung-neu", await _anmeldung.ErneuernNachAblehnungAsync("zugriff-aktualisierung-1", Ct));
        Assert.Equal(2, _handler.Anfragen.Count(a => a.Pfad == "/oauth2/token"));
    }

    [Fact]
    public async Task NetzfehlerBeimErneuernLaesstDenZugangStehen()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        await _anmeldung.WiederherstellenAsync(Ct);
        Erneuerung = _ => throw new HttpRequestException("offline");

        var fehler = await Assert.ThrowsAsync<TwitchFehler>(() => _anmeldung.ErneuernNachAblehnungAsync("zugriff-1", Ct));

        Assert.IsNotType<TwitchAnmeldeFehler>(fehler);
        Assert.Equal(AnmeldeZustand.Angemeldet, _anmeldung.Zustand);
        Assert.Equal("zugriff-1", _anmeldung.Zugang!.ZugriffsToken);
    }

    [Fact]
    public async Task StuendlichePruefungErkenntWiderrufenenZugang()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        await _anmeldung.WiederherstellenAsync(Ct);
        Pruefung = () => FalscherHttpHandler.Leer(HttpStatusCode.Unauthorized);
        Erneuerung = _ => FalscherHttpHandler.Json("""{"status":400,"message":"Invalid refresh token"}""", HttpStatusCode.BadRequest);

        _zeit.Advance(TimeSpan.FromMinutes(59));
        await Warten.KurzAsync();
        Assert.Single(_handler.Anfragen, a => a.Pfad == "/oauth2/validate");

        await Warten.BisAsync(() => _anmeldung.Zustand == AnmeldeZustand.Abgelaufen, () => _zeit.Advance(TimeSpan.FromSeconds(30)));
        Assert.Equal(2, _ereignisse);
        Assert.Null(_speicher.Inhalt);
    }

    [Fact]
    public async Task AbmeldenWiderruftUndLoescht()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        await _anmeldung.WiederherstellenAsync(Ct);

        await _anmeldung.AbmeldenAsync(Ct);

        var widerruf = _handler.Anfragen.Single(a => a.Pfad == "/oauth2/revoke").Formular();
        Assert.Equal(TestWerte.ClientId, widerruf["client_id"]);
        Assert.Equal("zugriff-1", widerruf["token"]);
        Assert.Null(_speicher.Inhalt);
        Assert.Equal(AnmeldeZustand.Abgemeldet, _anmeldung.Zustand);
        Assert.Equal(2, _ereignisse);

        // Nach dem Abmelden prüft niemand mehr.
        _zeit.Advance(TimeSpan.FromHours(2));
        await Warten.KurzAsync();
        Assert.Single(_handler.Anfragen, a => a.Pfad == "/oauth2/validate");
    }

    [Fact]
    public async Task AbmeldenKlapptAuchWennDerWiderrufScheitert()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        await _anmeldung.WiederherstellenAsync(Ct);
        _widerrufScheitert = true;

        await _anmeldung.AbmeldenAsync(Ct);

        Assert.Equal(AnmeldeZustand.Abgemeldet, _anmeldung.Zustand);
        Assert.Null(_speicher.Inhalt);
    }

    private HttpResponseMessage Beantworten(AufgezeichneteAnfrage anfrage)
    {
        switch (anfrage.Pfad)
        {
            case "/oauth2/device":
                return FalscherHttpHandler.Json(GeraeteAntwort);
            case "/oauth2/validate":
                return Pruefung();
            case "/oauth2/revoke":
                return _widerrufScheitert ? throw new HttpRequestException("offline") : FalscherHttpHandler.Leer(HttpStatusCode.OK);
            case "/helix/users":
                return _helixScheitert ? FalscherHttpHandler.Leer(HttpStatusCode.InternalServerError) : FalscherHttpHandler.Json(NutzerAntwort);
            case "/oauth2/token" when anfrage.Formular()["grant_type"] == "refresh_token":
                return Erneuerung(anfrage);
            case "/oauth2/token":
                lock (_geraeteAbfragen)
                    _geraeteAbfragen.Add(_zeit.GetUtcNow());
                return _geraeteToken.Dequeue()();
            default:
                throw new InvalidOperationException($"Unerwartete Anfrage {anfrage.Adresse}");
        }
    }

    private static HttpResponseMessage PruefAntwort(string clientId, int gueltigSekunden = 5520838) => FalscherHttpHandler.Json($$"""
        {"client_id":"{{clientId}}","login":"ich","scopes":{{System.Text.Json.JsonSerializer.Serialize(TwitchBerechtigungen.Alle)}},"user_id":"1000","expires_in":{{gueltigSekunden}}}
        """);

    private static HttpResponseMessage OAuthFehler(string meldung) =>
        FalscherHttpHandler.Json($$"""{"status":400,"message":"{{meldung}}"}""", HttpStatusCode.BadRequest);

    private void TokensNichtProtokolliert() =>
        Assert.DoesNotContain(_logger.Eintraege, e => e.Text.Contains("zugriff-", StringComparison.Ordinal)
                                                       || e.Text.Contains("aktualisierung-", StringComparison.Ordinal)
                                                       || e.Text.Contains("geraet-geheim", StringComparison.Ordinal));

    private sealed class SpeicherFake : IZugangsSpeicher
    {
        public TwitchZugang? Inhalt { get; set; }

        public Task<TwitchZugang?> LadenAsync(CancellationToken ct) => Task.FromResult(Inhalt);

        public Task SpeichernAsync(TwitchZugang? zugang, CancellationToken ct)
        {
            Inhalt = zugang;
            return Task.CompletedTask;
        }
    }
}
