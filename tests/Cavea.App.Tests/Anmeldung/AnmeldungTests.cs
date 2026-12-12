using System.Net.Http;
using Cavea.App.Anmeldung;
using Cavea.App.Infrastruktur;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Chat;
using Cavea.Core.Einstellungen;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cavea.App.Tests.Anmeldung;

public sealed class AnmeldungViewModelTests
{
    private static readonly GeraeteAnmeldung Geraet = new(
        "geraetecode", "ABCD-EFGH", new Uri("https://www.twitch.tv/activate"), new DateTimeOffset(2026, 10, 25, 12, 30, 0, TimeSpan.Zero), TimeSpan.FromSeconds(5));

    private readonly ITwitchAnmeldung _anmeldung = Substitute.For<ITwitchAnmeldung>();
    private readonly IBrowserStarter _browser = Substitute.For<IBrowserStarter>();
    private readonly IZwischenablage _zwischenablage = Substitute.For<IZwischenablage>();

    [Fact]
    public async Task Erfolgreiche_Freigabe_schliesst_den_Dialog_mit_true()
    {
        _anmeldung.AnmeldungBeginnenAsync(Arg.Any<CancellationToken>()).Returns(Geraet);
        using var viewModel = ViewModel();
        bool? ergebnis = null;
        viewModel.SchliessenAngefordert += (_, e) => ergebnis = e;

        await viewModel.StartenAsync();

        Assert.True(ergebnis);
        Assert.Equal("ABCD-EFGH", viewModel.NutzerCode);
        Assert.Equal(AnmeldePhase.Erfolgreich, viewModel.Phase);
        await _anmeldung.Received(1).AnmeldungAbschliessenAsync(Geraet, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Waehrend_des_Wartens_lassen_sich_Browser_oeffnen_und_Code_kopieren()
    {
        var freigabe = new TaskCompletionSource();
        _anmeldung.AnmeldungBeginnenAsync(Arg.Any<CancellationToken>()).Returns(Geraet);
        _anmeldung.AnmeldungAbschliessenAsync(Geraet, Arg.Any<CancellationToken>()).Returns(freigabe.Task);
        _browser.Oeffnen(Arg.Any<Uri>()).Returns(true);
        _zwischenablage.TextSetzen(Arg.Any<string>()).Returns(true);
        using var viewModel = ViewModel();

        var laufend = viewModel.StartenAsync();
        Assert.Equal(AnmeldePhase.WartetAufFreigabe, viewModel.Phase);
        Assert.True(viewModel.Wartet);

        viewModel.BrowserOeffnenCommand.Execute(null);
        viewModel.CodeKopierenCommand.Execute(null);

        _browser.Received(1).Oeffnen(Geraet.PruefAdresse);
        _zwischenablage.Received(1).TextSetzen("ABCD-EFGH");
        Assert.Equal("Code kopiert.", viewModel.Hinweis);

        freigabe.SetResult();
        await laufend;
    }

    [Fact]
    public async Task Ablehnung_zeigt_den_Fehler_und_erlaubt_einen_neuen_Versuch()
    {
        _anmeldung.AnmeldungBeginnenAsync(Arg.Any<CancellationToken>()).Returns(Geraet);
        _anmeldung.AnmeldungAbschliessenAsync(Geraet, Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new TwitchAnmeldeFehler("Der Code ist abgelaufen.")), Task.CompletedTask);
        using var viewModel = ViewModel();
        bool? ergebnis = null;
        viewModel.SchliessenAngefordert += (_, e) => ergebnis = e;

        await viewModel.StartenAsync();

        Assert.Equal(AnmeldePhase.Fehlgeschlagen, viewModel.Phase);
        Assert.Equal("Der Code ist abgelaufen.", viewModel.Fehler);
        Assert.True(viewModel.ErneutVersuchenCommand.CanExecute(null));

        await viewModel.ErneutVersuchenCommand.ExecuteAsync(null);
        Assert.True(ergebnis);
    }

    [Fact]
    public async Task Ohne_Netz_gibt_es_eine_verstaendliche_Meldung()
    {
        _anmeldung.AnmeldungBeginnenAsync(Arg.Any<CancellationToken>()).Returns<GeraeteAnmeldung>(_ => throw new HttpRequestException("DNS"));
        using var viewModel = ViewModel();

        await viewModel.StartenAsync();

        Assert.StartsWith("Twitch ist gerade nicht erreichbar.", viewModel.Fehler, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Abbrechen_bricht_das_Warten_ab_und_schliesst_mit_false()
    {
        _anmeldung.AnmeldungBeginnenAsync(Arg.Any<CancellationToken>()).Returns(Geraet);
        _anmeldung.AnmeldungAbschliessenAsync(Geraet, Arg.Any<CancellationToken>())
            .Returns(ci => Task.Delay(Timeout.Infinite, ci.Arg<CancellationToken>()));
        using var viewModel = ViewModel();
        bool? ergebnis = null;
        viewModel.SchliessenAngefordert += (_, e) => ergebnis = e;

        var laufend = viewModel.StartenAsync();
        viewModel.AbbrechenCommand.Execute(null);
        await laufend;

        Assert.False(ergebnis);
    }

    private AnmeldungViewModel ViewModel() => new(_anmeldung, _browser, _zwischenablage, NullLogger<AnmeldungViewModel>.Instance);
}

public sealed class EinrichtungViewModelTests
{
    [Theory]
    [InlineData("", "Bitte die Client-ID eintragen.")]
    [InlineData("zu kurz", "Die Client-ID besteht aus 20 bis 50 Buchstaben und Ziffern, ohne Leerzeichen.")]
    [InlineData("abcdefghij0123456789abcdefghij", null)]
    [InlineData("  abcdefghij0123456789abcdefghij  ", null)]
    public void Client_ID_wird_geprueft(string eingabe, string? fehler) =>
        Assert.Equal(fehler, EinrichtungViewModel.ClientIdPruefen(eingabe));

    [Fact]
    public async Task Speichern_schreibt_die_Client_ID_in_die_Einstellungen()
    {
        var einstellungen = new FakeEinstellungen();
        var viewModel = new EinrichtungViewModel(einstellungen, Substitute.For<IBrowserStarter>(), NullLogger<EinrichtungViewModel>.Instance)
        {
            ClientId = " abcdefghij0123456789abcdefghij ",
        };
        bool? ergebnis = null;
        viewModel.SchliessenAngefordert += (_, e) => ergebnis = e;

        await viewModel.SpeichernCommand.ExecuteAsync(null);

        Assert.Equal("abcdefghij0123456789abcdefghij", einstellungen.Aktuell.TwitchClientId);
        Assert.True(ergebnis);
    }

    [Fact]
    public void Konsole_oeffnet_die_Twitch_Entwicklerkonsole()
    {
        var browser = Substitute.For<IBrowserStarter>();
        var viewModel = new EinrichtungViewModel(new FakeEinstellungen(), browser, NullLogger<EinrichtungViewModel>.Instance);

        viewModel.KonsoleOeffnenCommand.Execute(null);

        browser.Received(1).Oeffnen(EinrichtungViewModel.KonsolenAdresse);
    }

    [Fact]
    public void Die_Einrichtung_nennt_den_fehlenden_Tresor_Eintrag_der_Client_ID()
    {
        var standard = new EinrichtungViewModel(new FakeEinstellungen(), Substitute.For<IBrowserStarter>(), NullLogger<EinrichtungViewModel>.Instance);
        Assert.StartsWith(
            Zugangstexte.Fehlt("apps/windows/cavea/oauth/CLIENT_ID", "apps/windows/cavea/oauth#CLIENT_ID"), standard.TresorHinweis, StringComparison.Ordinal);

        var eigener = new EinrichtungViewModel(
            new FakeEinstellungen(new Einstellungen { TwitchClientIdVerweis = "vault:secret/twitch#ID" }),
            Substitute.For<IBrowserStarter>(),
            NullLogger<EinrichtungViewModel>.Instance);
        Assert.Contains("„secret/twitch/ID“", eigener.TresorHinweis, StringComparison.Ordinal);
    }
}

public sealed class AnmeldungsKoordinatorTests : IDisposable
{
    private readonly ITwitchAnmeldung _anmeldung = Substitute.For<ITwitchAnmeldung>();
    private readonly FakeChatDienst _chat = new();
    private readonly IFluesterDienst _fluestern = Substitute.For<IFluesterDienst>();
    private readonly IDialogDienst _dialoge = Substitute.For<IDialogDienst>();
    private readonly SofortUiThread _ui = new();
    private readonly AnmeldungsKoordinator _koordinator;

    public AnmeldungsKoordinatorTests()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _koordinator = new AnmeldungsKoordinator(_anmeldung, _chat, _fluestern, _dialoge, _ui, NullLogger<AnmeldungsKoordinator>.Instance);
        _koordinator.Ueberwachen();
    }

    public void Dispose() => _koordinator.Dispose();

    [Fact]
    public void Abgelaufene_Anmeldung_fuehrt_zurueck_in_den_Anmeldedialog_und_verbindet_neu()
    {
        _dialoge.AnmeldungZeigen().Returns(_ =>
        {
            _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
            return true;
        });
        _chat.ZustandSetzen(VerbindungsZustand.Getrennt);
        _fluestern.Zustand.Returns(VerbindungsZustand.Getrennt);

        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgelaufen);
        _anmeldung.ZugangGeaendert += Raise.Event();

        _dialoge.Received(1).AnmeldungZeigen();
        Assert.Equal(1, _chat.AnzahlVerbinden);
        _fluestern.Received(1).StartenAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Der_Dialog_oeffnet_eingereiht_nicht_mitten_im_ausloesenden_Vorgang()
    {
        _ui.EinreihenZurueckhalten = true;
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgelaufen);

        _anmeldung.ZugangGeaendert += Raise.Event();
        _dialoge.DidNotReceive().AnmeldungZeigen();

        _ui.AllesAbarbeiten();
        _dialoge.Received(1).AnmeldungZeigen();
    }

    [Fact]
    public void Erneuerter_Zugang_oeffnet_keinen_Dialog()
    {
        _anmeldung.ZugangGeaendert += Raise.Event();

        _dialoge.DidNotReceive().AnmeldungZeigen();
    }

    [Fact]
    public void Wer_sich_selbst_abmeldet_bekommt_keinen_Dialog()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);

        _anmeldung.ZugangGeaendert += Raise.Event();

        _dialoge.DidNotReceive().AnmeldungZeigen();
    }

    [Fact]
    public void Wiederholte_Meldung_desselben_Ablaufs_oeffnet_nur_einen_Dialog()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgelaufen);

        _anmeldung.ZugangGeaendert += Raise.Event();
        _anmeldung.ZugangGeaendert += Raise.Event();

        _dialoge.Received(1).AnmeldungZeigen();
    }

    [Fact]
    public void Abgebrochener_Dialog_verbindet_nichts()
    {
        _dialoge.AnmeldungZeigen().Returns(false);
        _chat.ZustandSetzen(VerbindungsZustand.Getrennt);
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgelaufen);

        _anmeldung.ZugangGeaendert += Raise.Event();

        _dialoge.Received(1).AnmeldungZeigen();
        Assert.Equal(0, _chat.AnzahlVerbinden);
    }

    [Fact]
    public async Task Verbinden_laesst_bestehende_Verbindungen_in_Ruhe()
    {
        _fluestern.Zustand.Returns(VerbindungsZustand.Verbunden);

        await _koordinator.VerbindenAsync();

        Assert.Equal(0, _chat.AnzahlVerbinden);
        await _fluestern.DidNotReceive().StartenAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ohne_Anmeldung_wird_nichts_verbunden()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _chat.ZustandSetzen(VerbindungsZustand.Getrennt);
        _fluestern.Zustand.Returns(VerbindungsZustand.Getrennt);

        await _koordinator.VerbindenAsync();

        Assert.Equal(0, _chat.AnzahlVerbinden);
        await _fluestern.DidNotReceive().StartenAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Anmelden_auf_Wunsch_zeigt_den_Dialog_und_verbindet()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _dialoge.AnmeldungZeigen().Returns(_ =>
        {
            _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
            return true;
        });
        _chat.ZustandSetzen(VerbindungsZustand.Getrennt);

        Assert.True(await _koordinator.AnmeldenAsync());

        Assert.Equal(1, _chat.AnzahlVerbinden);
    }

    [Fact]
    public void Nach_dem_Freigeben_wird_nicht_mehr_reagiert()
    {
        _koordinator.Dispose();
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgelaufen);

        _anmeldung.ZugangGeaendert += Raise.Event();

        _dialoge.DidNotReceive().AnmeldungZeigen();
    }
}
