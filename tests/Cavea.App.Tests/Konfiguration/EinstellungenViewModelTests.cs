using System.Net.Http;
using Cavea.App.Anmeldung;
using Cavea.App.Infrastruktur;
using Cavea.App.Konfiguration;
using Cavea.App.Tests.Hilfen;
using Cavea.App.Web;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Einstellungen;
using Cavea.Core.Twitch;
using Cavea.Core.Updates;
using Cavea.Core.Yamtrack;
using Cavea.Wiedergabe.Schattenplayer;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cavea.App.Tests.Konfiguration;

public sealed class EinstellungenViewModelTests
{
    private const string ClientId = "abcdefghij0123456789abcdefghij";

    private readonly FakeEinstellungen _einstellungen = new(new Einstellungen { TwitchClientId = ClientId });
    private readonly ITwitchAnmeldung _anmeldung = Substitute.For<ITwitchAnmeldung>();
    private readonly IApiAnmeldung _apiAnmeldung = Substitute.For<IApiAnmeldung>();
    private readonly IDialogDienst _dialoge = Substitute.For<IDialogDienst>();
    private readonly IYamtrackScrobbler _yamtrack = FakeYamtrack.Scrobbler();
    private readonly IWindowsStart _windowsStart = Substitute.For<IWindowsStart>();
    private readonly IUpdateDienst _updates = FakeUpdates.Dienst();
    private readonly IAnmeldedaten _anmeldedaten = Substitute.For<IAnmeldedaten>();
    private readonly IAnmeldedatenSchreiber _schreiber = Substitute.For<IAnmeldedatenSchreiber>();

    [Fact]
    public async Task Speichern_uebernimmt_alle_Felder_ueber_AendernAsync()
    {
        using var viewModel = ViewModel();
        viewModel.StreamlinkPfad = @"C:\Tools\streamlink.exe";
        viewModel.Qualitaet = "720p60";
        viewModel.NiedrigeLatenz = false;
        viewModel.Lautstaerke = 35;
        viewModel.ChatAndockseite = viewModel.Andockseiten.Single(o => o.Wert == Andockseite.Unten);
        viewModel.ZeitstempelAnzeigen = false;
        viewModel.Hervorhebungen = "cavea\r\nmpv, Cavea";
        viewModel.ChatPuffer = "800";
        viewModel.StandardLayout = viewModel.Layouts.Single(o => o.Wert == MultiviewLayout.Raster);
        viewModel.TrackingAktiv = false;
        viewModel.VordergrundPlatzAktiv = false;
        viewModel.DurchscheinenderHintergrund = false;
        bool? ergebnis = null;
        viewModel.SchliessenAngefordert += (_, e) => ergebnis = e;

        await viewModel.SpeichernCommand.ExecuteAsync(null);

        var e = _einstellungen.Aktuell;
        Assert.True(ergebnis);
        Assert.Equal(@"C:\Tools\streamlink.exe", e.StreamlinkPfad);
        Assert.Equal("720p60", e.Qualitaet);
        Assert.False(e.NiedrigeLatenz);
        Assert.Equal(35, e.Lautstaerke);
        Assert.Equal(Andockseite.Unten, e.ChatAndockseite);
        Assert.False(e.ZeitstempelAnzeigen);
        Assert.Equal(["cavea", "mpv"], e.Hervorhebungen);
        Assert.Equal(800, e.ChatPuffer);
        Assert.Equal(MultiviewLayout.Raster, e.StandardLayout);
        Assert.False(e.TrackingAktiv);
        Assert.False(e.VordergrundPlatzAktiv);
        Assert.False(e.DurchscheinenderHintergrund);
    }

    [Theory]
    [InlineData("10")]
    [InlineData("abc")]
    [InlineData("99999")]
    public void Ungueltiger_Puffer_verhindert_das_Speichern(string puffer)
    {
        using var viewModel = ViewModel();

        viewModel.ChatPuffer = puffer;

        Assert.False(viewModel.SpeichernCommand.CanExecute(null));
        Assert.Equal("Der Chat-Puffer muss eine Zahl zwischen 50 und 5000 sein.", viewModel.Fehler);
    }

    [Fact]
    public void Ungueltige_Client_ID_verhindert_das_Speichern()
    {
        using var viewModel = ViewModel();

        viewModel.ClientId = "kurz";

        Assert.False(viewModel.SpeichernCommand.CanExecute(null));
    }

    [Fact]
    public async Task Neue_Client_ID_bietet_eine_neue_Anmeldung_an()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _dialoge.Bestaetigen(Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        using var viewModel = ViewModel();
        viewModel.ClientId = "zyxwvutsrq0123456789zyxwvutsrq";

        await viewModel.SpeichernCommand.ExecuteAsync(null);

        await _anmeldung.Received(1).AbmeldenAsync(Arg.Any<CancellationToken>());
        await _apiAnmeldung.Received(1).AnmeldenAsync();
    }

    [Fact]
    public async Task Fehler_beim_Abmelden_sperrt_das_Speichern_nicht()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _anmeldung.AbmeldenAsync(Arg.Any<CancellationToken>()).Returns(Task.FromException(new HttpRequestException("kein Netz")));
        using var viewModel = ViewModel();

        await viewModel.AbmeldenCommand.ExecuteAsync(null);

        Assert.Equal("Abmelden fehlgeschlagen: kein Netz", viewModel.AbmeldeFehler);
        Assert.Null(viewModel.Fehler);
        Assert.True(viewModel.SpeichernCommand.CanExecute(null));
    }

    [Fact]
    public async Task Fehler_beim_Speichern_bleibt_im_Dialog_und_erlaubt_einen_neuen_Versuch()
    {
        var einstellungen = Substitute.For<IEinstellungen>();
        einstellungen.Aktuell.Returns(new Einstellungen { TwitchClientId = ClientId });
        einstellungen.AendernAsync(Arg.Any<Func<Einstellungen, Einstellungen>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new IOException("Datenträger voll")));
        using var viewModel = ViewModel(einstellungen);
        bool? ergebnis = null;
        viewModel.SchliessenAngefordert += (_, e) => ergebnis = e;

        await viewModel.SpeichernCommand.ExecuteAsync(null);

        Assert.Null(ergebnis);
        Assert.Equal("Die Einstellungen ließen sich nicht speichern: Datenträger voll", viewModel.SpeicherFehler);
        Assert.True(viewModel.SpeichernCommand.CanExecute(null));
    }

    [Fact]
    public async Task Abgemeldet_bietet_die_API_Anmeldung_an()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        using var viewModel = ViewModel();

        Assert.False(viewModel.AbmeldenCommand.CanExecute(null));
        Assert.True(viewModel.AnmeldenCommand.CanExecute(null));

        await viewModel.AnmeldenCommand.ExecuteAsync(null);

        await _apiAnmeldung.Received(1).AnmeldenAsync();
    }

    [Fact]
    public void Anmeldestatus_wird_angezeigt()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _anmeldung.Zugang.Returns(new TwitchZugang("t", null, DateTimeOffset.MaxValue, [], "1", "ich", "Ich"));

        using var viewModel = ViewModel();

        Assert.Equal("Angemeldet als Ich", viewModel.AnmeldungText);
        Assert.True(viewModel.AbmeldenCommand.CanExecute(null));
    }

    [Fact]
    public void Streamlink_suchen_uebernimmt_die_gewaehlte_Datei()
    {
        _dialoge.DateiWaehlen(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>()).Returns(@"D:\streamlink\bin\streamlink.exe");
        using var viewModel = ViewModel();

        viewModel.StreamlinkSuchenCommand.Execute(null);

        Assert.Equal(@"D:\streamlink\bin\streamlink.exe", viewModel.StreamlinkPfad);
    }

    private EinstellungenViewModel ViewModel(IEinstellungen? einstellungen = null, Zugangsvorgaben? vorgaben = null) => new(
        einstellungen ?? _einstellungen,
        _anmeldung,
        _apiAnmeldung,
        new WebAnmeldungsStatus(Substitute.For<IWebProfil>(), _dialoge, NullLogger<WebAnmeldungsStatus>.Instance),
        _yamtrack,
        new ZugangsvorgabenQuelle(vorgaben ?? Zugangsvorgaben.Keine),
        _anmeldedaten,
        _schreiber,
        _windowsStart,
        _updates,
        Substitute.For<IBrowserStarter>(),
        TimeProvider.System,
        _dialoge,
        new SofortUiThread(),
        NullLogger<EinstellungenViewModel>.Instance);

    [Fact]
    public async Task Mit_Windows_starten_kommt_aus_Windows_und_wird_beim_Speichern_eingerichtet()
    {
        using var viewModel = ViewModel();
        Assert.False(viewModel.MitWindowsStarten);

        viewModel.MitWindowsStarten = true;
        await viewModel.SpeichernCommand.ExecuteAsync(null);

        _windowsStart.Received(1).Einrichten(true);
    }

    [Fact]
    public async Task Ohne_Start_mit_Windows_bleibt_Windows_unberuehrt_ein_vorhandener_Eintrag_wird_entfernt()
    {
        using (var unveraendert = ViewModel())
            await unveraendert.SpeichernCommand.ExecuteAsync(null);
        _windowsStart.DidNotReceiveWithAnyArgs().Einrichten(default);

        _windowsStart.IstEingerichtet.Returns(true);
        using var viewModel = ViewModel();
        Assert.True(viewModel.MitWindowsStarten);
        viewModel.MitWindowsStarten = false;
        await viewModel.SpeichernCommand.ExecuteAsync(null);

        _windowsStart.Received(1).Einrichten(false);
    }

    [Fact]
    public async Task Gesperrter_Run_Schluessel_meldet_einen_Fehler_und_speichert_nichts()
    {
        _windowsStart.When(w => w.Einrichten(true)).Do(_ => throw new UnauthorizedAccessException("Zugriff verweigert"));
        using var viewModel = ViewModel();
        viewModel.MitWindowsStarten = true;
        viewModel.Lautstaerke = 10;

        await viewModel.SpeichernCommand.ExecuteAsync(null);

        Assert.NotNull(viewModel.SpeicherFehler);
        Assert.NotEqual(10, _einstellungen.Aktuell.Lautstaerke);
    }

    [Fact]
    public void Vorgaben_aus_den_Anmeldedaten_sperren_ihre_Felder()
    {
        using var ohne = ViewModel();
        Assert.False(ohne.ClientIdVorgegeben || ohne.YamtrackAdresseVorgegeben || ohne.YamtrackTokenVorgegeben);

        using var viewModel = ViewModel(vorgaben: new Zugangsvorgaben("id", "https://yamtrack.example.org", "token"));

        Assert.True(viewModel.ClientIdVorgegeben);
        Assert.True(viewModel.YamtrackAdresseVorgegeben);
        Assert.True(viewModel.YamtrackTokenVorgegeben);
        Assert.False(viewModel.YamtrackTokenEntfernenCommand.CanExecute(null));
        Assert.Contains("apps/server/yamtrack/api-cavea/TOKEN", viewModel.YamtrackTokenText, StringComparison.Ordinal);
        Assert.Contains("apps/windows/cavea/oauth/CLIENT_ID", viewModel.ClientIdVorgabeText, StringComparison.Ordinal);
        Assert.Contains("apps/server/yamtrack/api-cavea/URL", viewModel.YamtrackAdresseVorgabeText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Eigene_Verweise_werden_geprueft_und_gespeichert_leer_heisst_Standard()
    {
        using var viewModel = ViewModel();
        // Der Platzhalter nennt die Vault-Quelle, nicht den Tresor-Namen (den zeigt nur der Bereich „Zugangsdaten“).
        Assert.Equal("Standard: apps/windows/cavea/oauth#CLIENT_ID", EinstellungenViewModel.ClientIdStandardText);
        Assert.Equal("Standard: apps/server/yamtrack/api-cavea#URL", EinstellungenViewModel.YamtrackAdresseStandardText);
        Assert.Equal("Standard: apps/server/yamtrack/api-cavea#TOKEN", EinstellungenViewModel.YamtrackTokenStandardText);

        viewModel.ClientIdVerweis = "vault:apps/data/x#ID";
        Assert.NotNull(viewModel.Fehler);
        Assert.False(viewModel.SpeichernCommand.CanExecute(null));

        viewModel.ClientIdVerweis = "  vault:apps/windows/eigene#CLIENT_ID ";
        viewModel.YamtrackTokenVerweis = "credman:mein/token";
        Assert.Null(viewModel.Fehler);
        await viewModel.SpeichernCommand.ExecuteAsync(null);

        Assert.Equal("vault:apps/windows/eigene#CLIENT_ID", _einstellungen.Aktuell.TwitchClientIdVerweis);
        Assert.Null(_einstellungen.Aktuell.YamtrackAdresseVerweis);
        Assert.Equal("credman:mein/token", _einstellungen.Aktuell.YamtrackTokenVerweis);

        // Der Standard-Eintrag als credman:-Name ist der Standard und wird leer gespeichert, ein anderer Name nach der
        // Namensregel bleibt stehen.
        viewModel.ClientIdVerweis = "credman:apps/windows/cavea/oauth/CLIENT_ID";
        viewModel.YamtrackTokenVerweis = "credman:apps/server/yamtrack/zweite/TOKEN";
        Assert.Null(viewModel.Fehler);
        await viewModel.SpeichernCommand.ExecuteAsync(null);

        Assert.Null(_einstellungen.Aktuell.TwitchClientIdVerweis);
        Assert.Equal("credman:apps/server/yamtrack/zweite/TOKEN", _einstellungen.Aktuell.YamtrackTokenVerweis);
    }

    [Fact]
    public async Task Yamtrack_speichert_Adresse_Schalter_und_neues_Token()
    {
        using var viewModel = ViewModel();
        viewModel.YamtrackAktiv = true;
        viewModel.YamtrackAdresse = "  https://yamtrack.example.org  ";
        viewModel.YamtrackToken = "neues-token";

        await viewModel.SpeichernCommand.ExecuteAsync(null);

        Assert.True(_einstellungen.Aktuell.YamtrackAktiv);
        Assert.Equal("https://yamtrack.example.org", _einstellungen.Aktuell.YamtrackAdresse);
        await _yamtrack.Received(1).TokenSpeichernAsync("neues-token", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Yamtrack_leeres_Tokenfeld_behaelt_das_gespeicherte_Token()
    {
        _yamtrack.HatToken.Returns(true);
        using var viewModel = ViewModel();
        viewModel.YamtrackAktiv = true;
        viewModel.YamtrackAdresse = "https://yamtrack.example.org";

        await viewModel.SpeichernCommand.ExecuteAsync(null);

        Assert.Null(viewModel.Fehler);
        await _yamtrack.DidNotReceive().TokenSpeichernAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false, "ftp://falsch", "", "Adresse")]
    [InlineData(true, "ftp://falsch", "token", "Adresse")]
    public void Yamtrack_Eingabefehler_sperren_das_Speichern(bool aktiv, string adresse, string token, string erwartet)
    {
        using var viewModel = ViewModel();
        viewModel.YamtrackAktiv = aktiv;
        viewModel.YamtrackAdresse = adresse;
        viewModel.YamtrackToken = token;

        Assert.Contains(erwartet, viewModel.Fehler, StringComparison.Ordinal);
        Assert.False(viewModel.SpeichernCommand.CanExecute(null));
    }

    [Fact]
    public async Task Yamtrack_laesst_sich_ohne_Eingabe_einschalten_die_fehlenden_Tresor_Eintraege_stehen_im_Hinweis()
    {
        using var viewModel = ViewModel();
        Assert.Null(viewModel.YamtrackTresorHinweis);

        viewModel.YamtrackAktiv = true;

        Assert.Null(viewModel.Fehler);
        Assert.True(viewModel.SpeichernCommand.CanExecute(null));
        Assert.Contains(Zugangstexte.Fehlt("apps/server/yamtrack/api-cavea/URL", "apps/server/yamtrack/api-cavea#URL"), viewModel.YamtrackTresorHinweis, StringComparison.Ordinal);
        Assert.Contains(Zugangstexte.Fehlt("apps/server/yamtrack/api-cavea/TOKEN", "apps/server/yamtrack/api-cavea#TOKEN"), viewModel.YamtrackTresorHinweis, StringComparison.Ordinal);

        // Eigener Pfad: Der Hinweis nennt dessen Eintrag; mit eingegebener Adresse fehlt nur noch das Token.
        viewModel.YamtrackTokenVerweis = "vault:apps/server/yamtrack/zweite#TOKEN";
        viewModel.YamtrackAdresse = "https://yamtrack.example.org";
        Assert.DoesNotContain("api-cavea/URL", viewModel.YamtrackTresorHinweis, StringComparison.Ordinal);
        Assert.Contains("„apps/server/yamtrack/zweite/TOKEN“", viewModel.YamtrackTresorHinweis, StringComparison.Ordinal);

        viewModel.YamtrackToken = "token";
        Assert.Null(viewModel.YamtrackTresorHinweis);

        viewModel.YamtrackToken = string.Empty;
        await viewModel.SpeichernCommand.ExecuteAsync(null);
        Assert.True(_einstellungen.Aktuell.YamtrackAktiv);
        await _yamtrack.DidNotReceive().TokenSpeichernAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ein_Vault_Verweis_auf_den_Standardpfad_wird_als_Standard_gespeichert()
    {
        using var viewModel = ViewModel();
        viewModel.ClientIdVerweis = "vault:apps/windows/cavea/oauth#CLIENT_ID";

        await viewModel.SpeichernCommand.ExecuteAsync(null);

        Assert.Null(_einstellungen.Aktuell.TwitchClientIdVerweis);
    }

    [Fact]
    public async Task Verbindung_testen_zeigt_das_Ergebnis()
    {
        _yamtrack.VerbindungTestenAsync("https://yamtrack.example.org", "token", Arg.Any<CancellationToken>())
            .Returns(new YamtrackPruefung(false, "Twitch ist in Yamtrack nicht aktiviert."));
        using var viewModel = ViewModel();
        viewModel.YamtrackAdresse = "https://yamtrack.example.org";
        viewModel.YamtrackToken = "token";

        await viewModel.YamtrackTestenCommand.ExecuteAsync(null);

        Assert.Equal("Twitch ist in Yamtrack nicht aktiviert.", viewModel.YamtrackPruefText);
        Assert.False(viewModel.YamtrackPruefungOk);
    }
}

public sealed class WebAnmeldungsStatusTests
{
    private readonly IWebProfil _profil = Substitute.For<IWebProfil>();
    private readonly IDialogDienst _dialoge = Substitute.For<IDialogDienst>();

    [Fact]
    public async Task Fehlender_Login_wird_gemeldet()
    {
        _profil.IstBeiTwitchAngemeldetAsync().Returns(false);
        var status = new WebAnmeldungsStatus(_profil, _dialoge, NullLogger<WebAnmeldungsStatus>.Instance);

        Assert.False(await status.PruefenAsync());

        Assert.True(status.FehltAnmeldung);
        Assert.Equal("Nicht bei twitch.tv angemeldet", status.StatusText);
    }

    [Fact]
    public async Task Sicherstellen_oeffnet_bei_Bedarf_die_Web_Anmeldung()
    {
        _profil.IstBeiTwitchAngemeldetAsync().Returns(false, true);
        var status = new WebAnmeldungsStatus(_profil, _dialoge, NullLogger<WebAnmeldungsStatus>.Instance);

        Assert.True(await status.SicherstellenAsync());

        _dialoge.Received(1).WebAnmeldungZeigen();
        Assert.False(status.FehltAnmeldung);
    }

    [Fact]
    public async Task Fehlendes_WebView2_wird_verstaendlich_gemeldet_ohne_Dialog()
    {
        _profil.IstBeiTwitchAngemeldetAsync().Returns<bool>(_ => throw new InvalidOperationException("Laufzeit fehlt"));
        var status = new WebAnmeldungsStatus(_profil, _dialoge, NullLogger<WebAnmeldungsStatus>.Instance);

        Assert.False(await status.SicherstellenAsync());

        Assert.Null(status.IstAngemeldet);
        Assert.Equal("WebView2 ist nicht verfügbar: Laufzeit fehlt", status.StatusText);
        _dialoge.DidNotReceive().WebAnmeldungZeigen();
    }

}

public sealed class TwitchNavigationsschutzTests
{
    [Theory]
    [InlineData("https://www.twitch.tv/popout/x/chat", true)]
    [InlineData("https://id.twitch.tv/oauth2", true)]
    [InlineData("https://twitch.tv/", true)]
    [InlineData("http://www.twitch.tv/", false)]
    [InlineData("https://eviltwitch.tv/", false)]
    [InlineData("https://example.org/twitch.tv", false)]
    public void Nur_twitch_tv_bleibt_im_eingebetteten_Fenster(string adresse, bool erwartet) =>
        Assert.Equal(erwartet, TwitchNavigationsschutz.ImFensterErlaubt(adresse, out _));

    [Theory]
    [InlineData("https://example.org/seite", "https://example.org/seite")]
    [InlineData("http://www.twitch.tv/", "http://www.twitch.tv/")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("file:///C:/Windows/system32/calc.exe", null)]
    [InlineData("kein link", null)]
    public void Fremde_Seiten_gehen_nur_als_Webadresse_an_den_Standardbrowser(string adresse, string? extern_)
    {
        Assert.False(TwitchNavigationsschutz.ImFensterErlaubt(adresse, out var ziel));
        Assert.Equal(extern_, ziel?.OriginalString);
    }

    [Fact]
    public void Popout_Adresse_des_Kanals()
    {
        var viewModel = new KanalpunkteViewModel(Substitute.For<IWebProfil>(), Substitute.For<IBrowserStarter>()) { Kanal = TestKanaele.A };

        Assert.Equal("https://www.twitch.tv/popout/alpha/chat?popout=", viewModel.Adresse!.AbsoluteUri);
        Assert.Equal("Kanalpunkte – Alpha", viewModel.Titel);
    }

    [Fact]
    public async Task Web_Anmeldung_schliesst_sich_sobald_der_Login_besteht()
    {
        var viewModel = new WebAnmeldungViewModel(Substitute.For<IWebProfil>(), Substitute.For<IBrowserStarter>(), NullLogger<WebAnmeldungViewModel>.Instance);
        bool? ergebnis = null;
        viewModel.SchliessenAngefordert += (_, e) => ergebnis = e;

        await viewModel.PruefenAsync(() => Task.FromResult(false));
        Assert.Null(ergebnis);

        await viewModel.PruefenAsync(() => Task.FromResult(true));
        Assert.True(ergebnis);
    }
}

public sealed class FehlermeldungTests
{
    [Fact]
    public void Twitch_Fehler_werden_unveraendert_gezeigt() =>
        Assert.Equal("Die Anmeldung ist abgelaufen.", GlobaleFehlerbehandlung.Meldungstext(new TwitchAnmeldeFehler("Die Anmeldung ist abgelaufen."), "C:\\logs"));

    [Fact]
    public void Hintergrundfehler_nennen_den_Vorgang()
    {
        var text = GlobaleFehlerbehandlung.Meldungstext(new HintergrundFehler(new InvalidOperationException("kaputt"), "Kanalpunkte öffnen"), "C:\\logs");

        Assert.StartsWith("„Kanalpunkte öffnen“ ist unerwartet fehlgeschlagen:", text, StringComparison.Ordinal);
        Assert.Contains("kaputt", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Andere_Fehler_bekommen_Kontext_und_den_Logordner()
    {
        var text = GlobaleFehlerbehandlung.Meldungstext(new InvalidOperationException("kaputt"), "C:\\logs");

        Assert.Contains("kaputt", text, StringComparison.Ordinal);
        Assert.Contains("Cavea läuft weiter", text, StringComparison.Ordinal);
        Assert.Contains("C:\\logs", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://example.org", true)]
    [InlineData("http://example.org", true)]
    [InlineData("file:///C:/Windows/system32/calc.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    public void Browser_oeffnet_nur_Webadressen(string adresse, bool erwartet) =>
        Assert.Equal(erwartet, SystemBrowser.IstWebadresse(new Uri(adresse)));
}
