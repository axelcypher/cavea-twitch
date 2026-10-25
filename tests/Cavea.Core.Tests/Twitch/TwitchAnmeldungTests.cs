using System.Net;
using System.Text.Json;
using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Twitch;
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

    private const string TokenAntwort = """
        {"access_token":"zugriff-1","expires_in":14146,"refresh_token":"aktualisierung-1","scope":["chat:read","chat:edit"],"token_type":"bearer"}
        """;

    private static readonly TimeSpan Intervall = TimeSpan.FromSeconds(5);

    private readonly TestUhr _zeit = new();
    private readonly SpeicherFake _speicher = new();
    private readonly ListenLogger<TwitchAnmeldung> _logger = new();
    private readonly Queue<Func<HttpResponseMessage>> _geraeteToken = new();
    private readonly List<DateTimeOffset> _geraeteAbfragen = [];
    private readonly FalscherHttpHandler _handler;
    private readonly TwitchAnmeldung _anmeldung;
    private readonly Signal _geaendert = new();
    private int _ereignisse;
    private bool _widerrufScheitert;
    private int _helixFehlversuche;

    public TwitchAnmeldungTests()
    {
        _handler = new FalscherHttpHandler(Beantworten);
        _anmeldung = new TwitchAnmeldung(_handler.AlsFabrik(), TestWerte.Einstellungen(), _speicher, _zeit, _logger);
        _anmeldung.ZugangGeaendert += (_, _) =>
        {
            Interlocked.Increment(ref _ereignisse);
            _geaendert.Melden();
        };
    }

    private Func<HttpResponseMessage> Pruefung { get; set; } = () => PruefAntwort(TestWerte.ClientId);

    private Func<AufgezeichneteAnfrage, HttpResponseMessage> Erneuerung { get; set; } = anfrage =>
        FalscherHttpHandler.Json($$"""
            {"access_token":"zugriff-{{anfrage.Formular()["refresh_token"]}}","refresh_token":"aktualisierung-neu","expires_in":14400,"scope":["chat:read"],"token_type":"bearer"}
            """);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _anmeldung.DisposeAsync();

    [Fact]
    public async Task Ohne_ClientId_keine_Anmeldung()
    {
        var anmeldung = new TwitchAnmeldung(_handler.AlsFabrik(), TestWerte.Einstellungen(clientId: " "), _speicher, _zeit, _logger);

        await Assert.ThrowsAsync<TwitchKonfigurationsFehler>(() => anmeldung.AnmeldungBeginnenAsync(Ct));
        Assert.Empty(_handler.Anfragen);
    }

    [Fact]
    public async Task Anmeldung_beginnen_fordert_Geraetecode_mit_allen_Berechtigungen_an()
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
        Assert.Equal(Intervall, geraet.Abfrageintervall);
        Assert.DoesNotContain("geraet-geheim", geraet.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ungueltige_ClientId_ist_Konfigurationsfehler()
    {
        var handler = new FalscherHttpHandler(_ => FalscherHttpHandler.Json("""{"status":400,"message":"invalid client"}""", HttpStatusCode.BadRequest));
        var anmeldung = new TwitchAnmeldung(handler.AlsFabrik(), TestWerte.Einstellungen(), _speicher, _zeit, _logger);

        var fehler = await Assert.ThrowsAsync<TwitchKonfigurationsFehler>(() => anmeldung.AnmeldungBeginnenAsync(Ct));
        Assert.Contains("invalid client", fehler.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Abschliessen_pollt_im_Intervall_verlangsamt_bei_slow_down_und_speichert()
    {
        _geraeteToken.Enqueue(() => OAuthFehler("authorization_pending"));
        _geraeteToken.Enqueue(() => OAuthFehler("slow_down"));
        _geraeteToken.Enqueue(() => FalscherHttpHandler.Json(TokenAntwort));
        var geraet = await _anmeldung.AnmeldungBeginnenAsync(Ct);

        var abschluss = _anmeldung.AnmeldungAbschliessenAsync(geraet, Ct);
        await IntervallAbwartenAsync(Intervall);
        await IntervallAbwartenAsync(Intervall);
        await IntervallAbwartenAsync(Intervall + TwitchAnmeldung.Verlangsamung);
        await abschluss;

        Assert.Equal([5, 10, 20], _geraeteAbfragen.Select(z => (int)(z - TestWerte.Start).TotalSeconds));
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

    [Theory]
    [InlineData("access_denied")]
    [InlineData("invalid device code")]
    [InlineData("expired_token")]
    [InlineData("irgendwas anderes")]
    public async Task Abgelehnte_oder_abgelaufene_Codes_sind_Anmeldefehler(string meldung)
    {
        _geraeteToken.Enqueue(() => OAuthFehler(meldung));
        var geraet = await _anmeldung.AnmeldungBeginnenAsync(Ct);

        var abschluss = _anmeldung.AnmeldungAbschliessenAsync(geraet, Ct);
        await IntervallAbwartenAsync(Intervall);

        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => abschluss);
        Assert.Equal(AnmeldeZustand.Abgemeldet, _anmeldung.Zustand);
        Assert.Null(_speicher.Inhalt);
    }

    [Fact]
    public async Task Code_laeuft_lokal_ab_wenn_niemand_freigibt()
    {
        _geraeteToken.Enqueue(() => OAuthFehler("authorization_pending"));
        _geraeteToken.Enqueue(() => OAuthFehler("authorization_pending"));
        var geraet = new GeraeteAnmeldung("geraet-geheim", "ABCDEFGH", new Uri("https://www.twitch.tv/activate"), TestWerte.Start.AddSeconds(12), Intervall);

        var abschluss = _anmeldung.AnmeldungAbschliessenAsync(geraet, Ct);
        await IntervallAbwartenAsync(Intervall);
        await IntervallAbwartenAsync(Intervall);
        await IntervallAbwartenAsync(Intervall);

        var fehler = await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => abschluss);
        Assert.Contains("abgelaufen", fehler.Message, StringComparison.Ordinal);
        Assert.Equal(2, _geraeteAbfragen.Count);
    }

    [Fact]
    public async Task Netzfehler_beim_Pollen_werden_uebergangen()
    {
        _geraeteToken.Enqueue(() => throw new HttpRequestException("kurz weg"));
        _geraeteToken.Enqueue(() => FalscherHttpHandler.Leer(HttpStatusCode.BadGateway));
        _geraeteToken.Enqueue(() => FalscherHttpHandler.Json(TokenAntwort));
        var geraet = await _anmeldung.AnmeldungBeginnenAsync(Ct);

        var abschluss = _anmeldung.AnmeldungAbschliessenAsync(geraet, Ct);
        for (var i = 0; i < 3; i++)
            await IntervallAbwartenAsync(Intervall);
        await abschluss;

        Assert.Equal(AnmeldeZustand.Angemeldet, _anmeldung.Zustand);
    }

    [Fact]
    public async Task Ohne_Helix_reicht_die_Tokenpruefung_fuer_das_Profil()
    {
        _helixFehlversuche = int.MaxValue;
        _geraeteToken.Enqueue(() => FalscherHttpHandler.Json(TokenAntwort));
        var geraet = await _anmeldung.AnmeldungBeginnenAsync(Ct);

        var abschluss = _anmeldung.AnmeldungAbschliessenAsync(geraet, Ct);
        await IntervallAbwartenAsync(Intervall);
        await abschluss;

        Assert.Equal(("1000", "ich", "ich"), (_anmeldung.Zugang!.NutzerId, _anmeldung.Zugang.Login, _anmeldung.Zugang.Anzeigename));
        Assert.Single(_handler.Anfragen, a => a.Pfad == "/oauth2/validate");
    }

    [Fact]
    public async Task Profil_wird_nach_Stoerung_erneut_versucht()
    {
        _helixFehlversuche = 1;
        Pruefung = () => FalscherHttpHandler.Leer(HttpStatusCode.ServiceUnavailable);
        _geraeteToken.Enqueue(() => FalscherHttpHandler.Json(TokenAntwort));
        var geraet = await _anmeldung.AnmeldungBeginnenAsync(Ct);

        var abschluss = _anmeldung.AnmeldungAbschliessenAsync(geraet, Ct);
        await IntervallAbwartenAsync(Intervall);
        await IntervallAbwartenAsync(TwitchAnmeldung.ProfilWiederholungsabstand);
        await abschluss;

        Assert.Equal("Ich", _anmeldung.Zugang!.Anzeigename);
        Assert.Equal(2, _handler.Anfragen.Count(a => a.Pfad == "/helix/users"));
        Assert.DoesNotContain(_handler.Anfragen, a => a.Pfad == "/oauth2/revoke");
    }

    [Fact]
    public async Task Laedt_das_Profil_endgueltig_nicht_wird_das_Token_widerrufen()
    {
        _helixFehlversuche = int.MaxValue;
        Pruefung = () => FalscherHttpHandler.Leer(HttpStatusCode.ServiceUnavailable);
        _geraeteToken.Enqueue(() => FalscherHttpHandler.Json(TokenAntwort));
        var geraet = await _anmeldung.AnmeldungBeginnenAsync(Ct);

        var abschluss = _anmeldung.AnmeldungAbschliessenAsync(geraet, Ct);
        await IntervallAbwartenAsync(Intervall);
        for (var versuch = 1; versuch < TwitchAnmeldung.ProfilVersuche; versuch++)
            await IntervallAbwartenAsync(TwitchAnmeldung.ProfilWiederholungsabstand * versuch);

        var fehler = await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => abschluss);
        Assert.Contains("Profil", fehler.Message, StringComparison.Ordinal);
        Assert.Equal(TwitchAnmeldung.ProfilVersuche, _handler.Anfragen.Count(a => a.Pfad == "/helix/users"));
        Assert.Equal("zugriff-1", _handler.Anfragen.Single(a => a.Pfad == "/oauth2/revoke").Formular()["token"]);
        Assert.Equal(AnmeldeZustand.Abgemeldet, _anmeldung.Zustand);
        Assert.Null(_speicher.Inhalt);
        TokensNichtProtokolliert();
    }

    [Fact]
    public async Task Ohne_Zugang_gibt_es_kein_Token()
    {
        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => _anmeldung.GueltigesTokenAsync(Ct));
        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => _anmeldung.ErneuernNachAblehnungAsync("zugriff-1", Ct));
    }

    [Fact]
    public async Task Wiederherstellen_ohne_gespeicherten_Zugang()
    {
        Assert.False(await _anmeldung.WiederherstellenAsync(Ct));
        Assert.Equal(AnmeldeZustand.Abgemeldet, _anmeldung.Zustand);
        Assert.Empty(_handler.Anfragen);
    }

    [Fact]
    public async Task Wiederherstellen_prueft_das_Token_bei_Twitch()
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
    public async Task Wiederherstellen_erneuert_abgelehntes_Token_und_speichert_sofort()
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
    public async Task Scheitert_die_Erneuerung_ist_der_Zugang_abgelaufen()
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
    public async Task Hat_eine_andere_Instanz_erneuert_gilt_deren_Aktualisierungstoken()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        await _anmeldung.WiederherstellenAsync(Ct);

        // Die zweite Instanz hat das gemeinsame Aktualisierungstoken schon eingelöst und ihr Ergebnis gespeichert.
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(4), "zugriff-anders", "aktualisierung-anders");
        Erneuerung = anfrage => anfrage.Formular()["refresh_token"] == "aktualisierung-1"
            ? FalscherHttpHandler.Json("""{"status":400,"message":"Invalid refresh token"}""", HttpStatusCode.BadRequest)
            : FalscherHttpHandler.Json("""{"access_token":"zugriff-drei","refresh_token":"aktualisierung-drei","expires_in":14400,"scope":["chat:read"]}""");

        Assert.Equal("zugriff-drei", await _anmeldung.ErneuernNachAblehnungAsync("zugriff-1", Ct));

        Assert.Equal(["aktualisierung-1", "aktualisierung-anders"], _handler.Anfragen.Where(a => a.Pfad == "/oauth2/token").Select(a => a.Formular()["refresh_token"]));
        Assert.Equal(AnmeldeZustand.Angemeldet, _anmeldung.Zustand);
        Assert.Equal("aktualisierung-drei", _speicher.Inhalt!.AktualisierungsToken);
    }

    [Fact]
    public async Task Ohne_neueres_Token_im_Speicher_bleibt_es_beim_Ablauf()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        await _anmeldung.WiederherstellenAsync(Ct);
        Erneuerung = _ => FalscherHttpHandler.Json("""{"status":400,"message":"Invalid refresh token"}""", HttpStatusCode.BadRequest);

        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => _anmeldung.ErneuernNachAblehnungAsync("zugriff-1", Ct));

        Assert.Single(_handler.Anfragen, a => a.Pfad == "/oauth2/token");
        Assert.Equal(AnmeldeZustand.Abgelaufen, _anmeldung.Zustand);
        Assert.Null(_speicher.Inhalt);
    }

    [Fact]
    public async Task Zugang_einer_anderen_Anwendung_gilt_als_abgelaufen()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        Pruefung = () => PruefAntwort("andere-client-id");

        Assert.False(await _anmeldung.WiederherstellenAsync(Ct));
        Assert.Equal(AnmeldeZustand.Abgelaufen, _anmeldung.Zustand);
    }

    [Fact]
    public async Task Ohne_Netz_wird_der_gespeicherte_Zugang_uebernommen_und_nach_einer_Minute_geprueft()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        Pruefung = () => throw new HttpRequestException("offline");

        Assert.True(await _anmeldung.WiederherstellenAsync(Ct));
        Assert.Equal(AnmeldeZustand.Angemeldet, _anmeldung.Zustand);

        Pruefung = () => PruefAntwort(TestWerte.ClientId);
        await IntervallAbwartenAsync(TwitchAnmeldung.PruefintervallNachFehler);
        await _handler.AnfragenAsync(anfragen => anfragen.Count(a => a.Pfad == "/oauth2/validate") == 2, "zweite Prüfung");
    }

    [Fact]
    public async Task Token_wird_kurz_vor_Ablauf_erneuert_aber_nur_einmal_fuer_parallele_Aufrufe()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        Pruefung = () => PruefAntwort(TestWerte.ClientId, gueltigSekunden: 3600);
        await _anmeldung.WiederherstellenAsync(Ct);
        Assert.Equal("zugriff-1", await _anmeldung.GueltigesTokenAsync(Ct));
        _zeit.Advance(TimeSpan.FromMinutes(56));

        var freigabe = new TaskCompletionSource();
        _handler.VorDerAntwort = () => freigabe.Task;
        var aufrufe = Enumerable.Range(0, 5).Select(_ => _anmeldung.GueltigesTokenAsync(Ct)).ToList();
        await _handler.AnfragenAsync(anfragen => anfragen.Any(a => a.Pfad == "/oauth2/token"), "Erneuerung unterwegs");
        freigabe.SetResult();
        var tokens = await Task.WhenAll(aufrufe);

        Assert.All(tokens, t => Assert.Equal("zugriff-aktualisierung-1", t));
        Assert.Single(_handler.Anfragen, a => a.Pfad == "/oauth2/token");
    }

    [Fact]
    public async Task Erneuern_nach_Ablehnung_nur_wenn_das_abgelehnte_Token_noch_aktuell_ist()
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
    public async Task Netzfehler_beim_Erneuern_laesst_den_Zugang_stehen()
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
    public async Task Stuendliche_Pruefung_erkennt_widerrufenen_Zugang()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        await _anmeldung.WiederherstellenAsync(Ct);
        Pruefung = () => FalscherHttpHandler.Leer(HttpStatusCode.Unauthorized);
        Erneuerung = _ => FalscherHttpHandler.Json("""{"status":400,"message":"Invalid refresh token"}""", HttpStatusCode.BadRequest);
        await _zeit.TimerAsync(rest => rest == TwitchAnmeldung.Pruefintervall, "stündliche Prüfung gestellt");

        // Vor Ablauf der Stunde feuert nichts.
        _zeit.Advance(TimeSpan.FromMinutes(59));
        Assert.Single(_handler.Anfragen, a => a.Pfad == "/oauth2/validate");

        _zeit.Advance(TimeSpan.FromMinutes(1));
        await _geaendert.BisAsync(() => _anmeldung.Zustand == AnmeldeZustand.Abgelaufen, "Zustand abgelaufen");
        Assert.Equal(2, _ereignisse);
        Assert.Null(_speicher.Inhalt);
    }

    [Fact]
    public async Task Abmelden_widerruft_und_loescht()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        await _anmeldung.WiederherstellenAsync(Ct);
        await _zeit.TimerAsync(rest => rest == TwitchAnmeldung.Pruefintervall, "stündliche Prüfung gestellt");

        await _anmeldung.AbmeldenAsync(Ct);

        var widerruf = _handler.Anfragen.Single(a => a.Pfad == "/oauth2/revoke").Formular();
        Assert.Equal(TestWerte.ClientId, widerruf["client_id"]);
        Assert.Equal("zugriff-1", widerruf["token"]);
        Assert.Null(_speicher.Inhalt);
        Assert.Equal(AnmeldeZustand.Abgemeldet, _anmeldung.Zustand);
        Assert.Equal(2, _ereignisse);

        // Nach dem Abmelden prüft niemand mehr: Kein Timer bleibt gestellt.
        await _zeit.KeinTimerMehrAsync("stündliche Prüfung beendet");
        _zeit.Advance(TimeSpan.FromHours(2));
        Assert.Single(_handler.Anfragen, a => a.Pfad == "/oauth2/validate");
    }

    [Fact]
    public async Task Abmelden_klappt_auch_wenn_der_Widerruf_scheitert()
    {
        _speicher.Inhalt = TestWerte.Zugang(TestWerte.Start.AddHours(1));
        await _anmeldung.WiederherstellenAsync(Ct);
        _widerrufScheitert = true;

        await _anmeldung.AbmeldenAsync(Ct);

        Assert.Equal(AnmeldeZustand.Abgemeldet, _anmeldung.Zustand);
        Assert.Null(_speicher.Inhalt);
    }

    /// <summary>Wartet, bis der nächste Timer mit genau dieser Restzeit gestellt ist, und lässt ihn ablaufen.</summary>
    private Task IntervallAbwartenAsync(TimeSpan rest) =>
        _zeit.VorstellenZuTimerAsync(r => r == rest, $"Timer über {rest.TotalSeconds} s");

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
            case "/helix/users" when Interlocked.Decrement(ref _helixFehlversuche) >= 0:
                return FalscherHttpHandler.Leer(HttpStatusCode.InternalServerError);
            case "/helix/users":
                return FalscherHttpHandler.Json(NutzerAntwort);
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
        {"client_id":"{{clientId}}","login":"ich","scopes":{{JsonSerializer.Serialize(TwitchBerechtigungen.Alle)}},"user_id":"1000","expires_in":{{gueltigSekunden}}}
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
