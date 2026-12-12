using Cavea.App.Anmeldung;
using Cavea.App.Infrastruktur;
using Cavea.App.Kanaele;
using Cavea.App.Streams;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace Cavea.App.Tests.Kanaele;

public sealed class SeitenleisteViewModelTests : IDisposable
{
    private readonly FakeKanalliste _kanalliste = new(TestKanaele.A, TestKanaele.B, TestKanaele.C);
    private readonly FakeLiveStatus _liveStatus = new();
    private readonly FakeEinstellungen _einstellungen = new();
    private readonly IKanalOeffner _oeffner = Substitute.For<IKanalOeffner>();
    private readonly IDialogDienst _dialoge = Substitute.For<IDialogDienst>();
    private readonly ITwitchAnmeldung _anmeldung = ChatUmgebung.AngemeldeteAnmeldung();
    private readonly IApiAnmeldung _apiAnmeldung = Substitute.For<IApiAnmeldung>();
    private readonly IProfilbilder _profilbilder = Substitute.For<IProfilbilder>();
    private readonly FakeBildCache _bilder = new();
    private readonly SeitenleisteViewModel _seitenleiste;

    public SeitenleisteViewModelTests()
    {
        _seitenleiste = Bauen();
        _seitenleiste.Starten();
    }

    public void Dispose() => _seitenleiste.Dispose();

    [Fact]
    public void Zeigt_nur_live_laufende_Kanaele_in_Rangfolge()
    {
        _liveStatus.Live(TestKanaele.C.Id);
        _liveStatus.Live(TestKanaele.A.Id, "Titel A", "Spiel", 1234);
        _liveStatus.Offline(TestKanaele.B.Id);
        _liveStatus.Live("fremd");

        Assert.Equal([TestKanaele.A, TestKanaele.C], _seitenleiste.AngezeigteKanaele.Select(k => k.Kanal));
        var a = _seitenleiste.AngezeigteKanaele[0];
        Assert.Equal(("Titel A", "Spiel", "1.234", "2:05"), (a.Titel, a.Kategorie, a.ZuschauerText, a.Laufzeit));
        Assert.Equal("LIVE · 2", _seitenleiste.Ueberschrift);
    }

    [Fact]
    public async Task Rangfolge_aendert_die_Reihenfolge_ohne_Eintraege_neu_zu_erzeugen()
    {
        _liveStatus.Live(TestKanaele.A.Id);
        _liveStatus.Live(TestKanaele.C.Id);
        var c = _seitenleiste.AngezeigteKanaele[1];

        await _kanalliste.VerschiebenAsync(TestKanaele.C.Id, 0, TestContext.Current.CancellationToken);

        Assert.Same(c, _seitenleiste.AngezeigteKanaele[0]);
    }

    [Fact]
    public void Offline_gehende_Kanaele_verschwinden()
    {
        _liveStatus.Live(TestKanaele.A.Id);

        _liveStatus.Offline(TestKanaele.A.Id);

        Assert.Empty(_seitenleiste.AngezeigteKanaele);
        Assert.Equal("Gerade ist keiner deiner Kanäle live.", _seitenleiste.LeerText);
    }

    [Fact]
    public void Klick_oeffnet_den_Stream()
    {
        _liveStatus.Live(TestKanaele.B.Id);

        _seitenleiste.OeffnenCommand.Execute(_seitenleiste.AngezeigteKanaele[0]);

        _oeffner.Received(1).Oeffnen(TestKanaele.B);
    }

    [Fact]
    public void Einklappen_und_Verwalten()
    {
        _seitenleiste.EinklappenUmschaltenCommand.Execute(null);
        _seitenleiste.VerwaltenCommand.Execute(null);

        Assert.True(_seitenleiste.IstEingeklappt);
        Assert.Equal("Seitenleiste ausklappen", _seitenleiste.EinklappenBeschriftung);
        _dialoge.Received(1).KanallisteVerwaltenZeigen();
    }

    [Fact]
    public void Eingeklappt_wird_gespeichert_und_beim_naechsten_Start_uebernommen()
    {
        _seitenleiste.EinklappenUmschaltenCommand.Execute(null);

        Assert.True(_einstellungen.Aktuell.SeitenleisteEingeklappt);

        using var neu = Bauen();
        neu.Starten();
        Assert.True(neu.IstEingeklappt);
        Assert.Equal(1, _einstellungen.AnzahlAenderungen);
    }

    [Fact]
    public void Abgemeldet_zeigt_alle_Kanaele_ohne_Live_Status_und_bietet_die_Anmeldung_an()
    {
        _liveStatus.Live(TestKanaele.B.Id);
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _anmeldung.ZugangGeaendert += Raise.Event();

        Assert.False(_seitenleiste.IstAngemeldet);
        Assert.Equal([TestKanaele.A, TestKanaele.B, TestKanaele.C], _seitenleiste.AngezeigteKanaele.Select(k => k.Kanal));
        Assert.All(_seitenleiste.AngezeigteKanaele, k => Assert.False(k.IstLive));
        Assert.Equal("KANÄLE · 3", _seitenleiste.Ueberschrift);
        Assert.NotNull(_seitenleiste.Hinweis);

        _seitenleiste.OeffnenCommand.Execute(_seitenleiste.AngezeigteKanaele[0]);
        _oeffner.Received(1).Oeffnen(TestKanaele.A);

        _seitenleiste.AnmeldenCommand.Execute(null);
        _apiAnmeldung.Received(1).AnmeldenAsync();
    }

    [Fact]
    public void Nach_der_Anmeldung_zeigt_die_Seitenleiste_wieder_nur_Live_Kanaele()
    {
        _liveStatus.Live(TestKanaele.B.Id);
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _anmeldung.ZugangGeaendert += Raise.Event();

        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _anmeldung.ZugangGeaendert += Raise.Event();

        Assert.True(_seitenleiste.IstAngemeldet);
        Assert.Null(_seitenleiste.Hinweis);
        var b = Assert.Single(_seitenleiste.AngezeigteKanaele);
        Assert.True(b.IstLive);
        Assert.Equal("LIVE · 1", _seitenleiste.Ueberschrift);
    }

    [Fact]
    public void Kanalbilder_kommen_aus_den_Profilbildern_und_werden_fuer_die_ganze_Liste_angefordert()
    {
        var adresse = new Uri("https://bild.test/alpha.png");
        _profilbilder.Adresse(TestKanaele.A.Id).Returns(adresse);

        _liveStatus.Live(TestKanaele.A.Id);
        _liveStatus.Live(TestKanaele.B.Id);

        var a = _seitenleiste.AngezeigteKanaele[0];
        var b = _seitenleiste.AngezeigteKanaele[1];
        Assert.Same(_bilder.Holen(adresse), a.Bild);
        Assert.Null(b.Bild);
        Assert.Equal("B", b.Kuerzel);
        _profilbilder.Received().Anfordern(Arg.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { TestKanaele.A.Id, TestKanaele.B.Id, TestKanaele.C.Id })));
    }

    [Fact]
    public void Nachgeladene_Kanalbilder_erscheinen_ohne_neue_Eintraege()
    {
        _liveStatus.Live(TestKanaele.B.Id);
        var b = _seitenleiste.AngezeigteKanaele[0];
        var adresse = new Uri("https://bild.test/beta.png");
        Assert.Null(b.Bild);

        _profilbilder.Adresse(TestKanaele.B.Id).Returns(adresse);
        _profilbilder.Geaendert += Raise.Event();

        Assert.Same(b, _seitenleiste.AngezeigteKanaele[0]);
        Assert.Equal(adresse, b.Bild?.Adresse);
    }

    [Fact]
    public void Nach_dem_Freigeben_kommen_keine_Bilder_mehr_an()
    {
        _liveStatus.Live(TestKanaele.A.Id);
        _seitenleiste.Dispose();

        _profilbilder.Adresse(TestKanaele.A.Id).Returns(new Uri("https://bild.test/alpha.png"));
        _profilbilder.Geaendert += Raise.Event();

        Assert.Null(_seitenleiste.AngezeigteKanaele[0].Bild);
    }

    [Fact]
    public void Der_Kanal_im_Vordergrund_ist_markiert()
    {
        _liveStatus.Live(TestKanaele.A.Id);
        _liveStatus.Live(TestKanaele.B.Id);

        _oeffner.VordergrundKanal.Returns(TestKanaele.B);
        _oeffner.VordergrundGeaendert += Raise.Event();

        Assert.Equal([false, true], _seitenleiste.AngezeigteKanaele.Select(k => k.IstGewaehlt));

        _oeffner.VordergrundKanal.Returns((Kanal?)null);
        _oeffner.VordergrundGeaendert += Raise.Event();

        Assert.All(_seitenleiste.AngezeigteKanaele, k => Assert.False(k.IstGewaehlt));
    }

    [Fact]
    public void Neue_Eintraege_uebernehmen_Auswahl_und_bekanntes_Bild_sofort()
    {
        var adresse = new Uri("https://bild.test/gamma.png");
        _profilbilder.Adresse(TestKanaele.C.Id).Returns(adresse);
        _oeffner.VordergrundKanal.Returns(TestKanaele.C);

        _liveStatus.Live(TestKanaele.C.Id);

        var c = Assert.Single(_seitenleiste.AngezeigteKanaele);
        Assert.True(c.IstGewaehlt);
        Assert.Equal(adresse, c.Bild?.Adresse);
    }

    private SeitenleisteViewModel Bauen()
    {
        var zeit = new FakeTimeProvider(DateTimeOffset.UnixEpoch + TimeSpan.FromHours(2) + TimeSpan.FromMinutes(5));
        return new SeitenleisteViewModel(_kanalliste, _liveStatus, _oeffner, _dialoge, _anmeldung, _apiAnmeldung, _profilbilder, _bilder,
            _einstellungen, new SofortUiThread(), zeit, NullLogger<SeitenleisteViewModel>.Instance);
    }
}

public sealed class KanallisteVerwaltenViewModelTests : IDisposable
{
    private readonly FakeKanalliste _kanalliste = new(TestKanaele.A, TestKanaele.B, TestKanaele.C);
    private readonly IKanalAufloeser _aufloeser = Substitute.For<IKanalAufloeser>();
    private readonly KanallisteVerwaltenViewModel _viewModel;

    public KanallisteVerwaltenViewModelTests()
    {
        _viewModel = new KanallisteVerwaltenViewModel(_kanalliste, _aufloeser, new FakeLiveStatus(), new SofortUiThread(), NullLogger<KanallisteVerwaltenViewModel>.Instance);
        _viewModel.Starten();
    }

    public void Dispose() => _viewModel.Dispose();

    [Fact]
    public async Task Hinzufuegen_loest_den_Namen_auf_und_haengt_den_Kanal_an()
    {
        _aufloeser.AufloesenAsync("twitch.tv/delta", Arg.Any<CancellationToken>()).Returns(TestKanaele.D);
        _viewModel.NeuerKanal = " twitch.tv/delta ";

        await _viewModel.HinzufuegenCommand.ExecuteAsync(null);

        Assert.Equal([TestKanaele.A, TestKanaele.B, TestKanaele.C, TestKanaele.D], _kanalliste.Eintraege);
        Assert.Equal(4, _viewModel.Eintraege.Count);
        Assert.Equal(string.Empty, _viewModel.NeuerKanal);
        Assert.Equal("Delta hinzugefügt.", _viewModel.Hinweis);
    }

    [Fact]
    public async Task Unbekannter_Kanal_ergibt_eine_Fehlermeldung()
    {
        _viewModel.NeuerKanal = "gibtsnicht";

        await _viewModel.HinzufuegenCommand.ExecuteAsync(null);

        Assert.Equal("Einen Kanal „gibtsnicht“ gibt es nicht.", _viewModel.Fehler);
        Assert.Equal(3, _kanalliste.Eintraege.Count);
    }

    [Fact]
    public async Task Twitch_Fehler_werden_verstaendlich_angezeigt()
    {
        _aufloeser.AufloesenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns<Kanal?>(_ => throw new TwitchFehler("Twitch antwortet gerade nicht."));
        _viewModel.NeuerKanal = "alpha";

        await _viewModel.HinzufuegenCommand.ExecuteAsync(null);

        Assert.Equal("Twitch antwortet gerade nicht.", _viewModel.Fehler);
        Assert.False(_viewModel.Arbeitet);
    }

    [Fact]
    public async Task Hoch_und_runter_verschieben_in_der_Rangfolge_und_behalten_die_Auswahl()
    {
        _viewModel.Ausgewaehlt = _viewModel.Eintraege[2];

        await _viewModel.HochCommand.ExecuteAsync(null);

        Assert.Equal([TestKanaele.A, TestKanaele.C, TestKanaele.B], _kanalliste.Eintraege);
        Assert.Equal(TestKanaele.C, _viewModel.Ausgewaehlt!.Kanal);
        Assert.Equal(2, _viewModel.Ausgewaehlt.Rang);

        await _viewModel.RunterCommand.ExecuteAsync(null);
        Assert.Equal([TestKanaele.A, TestKanaele.B, TestKanaele.C], _kanalliste.Eintraege);
    }

    [Fact]
    public void Ganz_oben_geht_nicht_hoch_ganz_unten_nicht_runter()
    {
        _viewModel.Ausgewaehlt = _viewModel.Eintraege[0];
        Assert.False(_viewModel.HochCommand.CanExecute(null));
        Assert.True(_viewModel.RunterCommand.CanExecute(null));

        _viewModel.Ausgewaehlt = _viewModel.Eintraege[2];
        Assert.False(_viewModel.RunterCommand.CanExecute(null));
    }

    [Fact]
    public async Task Ziehen_verschiebt_an_die_Zielposition()
    {
        await _viewModel.VerschiebenAsync(_viewModel.Eintraege[0], 2);

        Assert.Equal([TestKanaele.B, TestKanaele.C, TestKanaele.A], _kanalliste.Eintraege);
    }

    [Fact]
    public async Task Entfernen_waehlt_den_Nachfolger()
    {
        _viewModel.Ausgewaehlt = _viewModel.Eintraege[1];

        await _viewModel.EntfernenCommand.ExecuteAsync(null);

        Assert.Equal([TestKanaele.A, TestKanaele.C], _kanalliste.Eintraege);
        Assert.Equal(TestKanaele.C, _viewModel.Ausgewaehlt!.Kanal);
    }

    [Fact]
    public async Task Autostart_laesst_sich_je_Eintrag_oder_fuer_den_ausgewaehlten_umschalten()
    {
        await _viewModel.AutostartUmschaltenCommand.ExecuteAsync(_viewModel.Eintraege[2]);

        Assert.Equal([TestKanaele.C.Id], _kanalliste.Autostart);
        Assert.True(_viewModel.Eintraege[2].Autostart);
        Assert.Equal("3. Gamma, Autostart", _viewModel.Eintraege[2].Beschreibung);
        Assert.Equal(TestKanaele.C, _viewModel.Ausgewaehlt!.Kanal);

        await _viewModel.AutostartUmschaltenCommand.ExecuteAsync(null);

        Assert.Empty(_kanalliste.Autostart);
        Assert.False(_viewModel.Eintraege[2].Autostart);
    }

    [Fact]
    public async Task Import_bietet_nur_neue_gefolgte_Kanaele_an_und_fuegt_die_Auswahl_hinzu()
    {
        var epsilon = new Kanal("5", "epsilon", "Epsilon");
        _aufloeser.GefolgteKanaeleAsync(Arg.Any<CancellationToken>()).Returns([TestKanaele.A, TestKanaele.D, epsilon]);

        await _viewModel.GefolgteLadenCommand.ExecuteAsync(null);
        Assert.Equal([TestKanaele.D, epsilon], _viewModel.ImportKandidaten.Select(k => k.Kanal));

        _viewModel.ImportFilter = "eps";
        Assert.Equal([epsilon], _viewModel.ImportKandidaten.Select(k => k.Kanal));
        _viewModel.AlleAuswaehlenCommand.Execute(null);
        _viewModel.ImportFilter = string.Empty;

        await _viewModel.ImportierenCommand.ExecuteAsync(null);

        Assert.Equal([TestKanaele.A, TestKanaele.B, TestKanaele.C, epsilon], _kanalliste.Eintraege);
        Assert.Equal([TestKanaele.D], _viewModel.ImportKandidaten.Select(k => k.Kanal));
        Assert.Equal("1 Kanal hinzugefügt.", _viewModel.Hinweis);
    }

    [Fact]
    public void Aenderungen_von_aussen_erscheinen_im_Dialog()
    {
        _kanalliste.HinzufuegenAsync(TestKanaele.D, CancellationToken.None);

        Assert.Equal(4, _viewModel.Eintraege.Count);
    }
}

public sealed class KanalOeffnenViewModelTests
{
    private readonly IKanalAufloeser _aufloeser = Substitute.For<IKanalAufloeser>();

    [Fact]
    public async Task Gefundener_Kanal_schliesst_den_Dialog_mit_Ergebnis()
    {
        _aufloeser.AufloesenAsync("alpha", Arg.Any<CancellationToken>()).Returns(TestKanaele.A);
        using var viewModel = new KanalOeffnenViewModel(_aufloeser, NullLogger<KanalOeffnenViewModel>.Instance) { Eingabe = "alpha" };
        bool? ergebnis = null;
        viewModel.SchliessenAngefordert += (_, e) => ergebnis = e;

        await viewModel.OeffnenCommand.ExecuteAsync(null);

        Assert.Equal(TestKanaele.A, viewModel.Ergebnis);
        Assert.True(ergebnis);
    }

    [Fact]
    public async Task Unbekannter_Kanal_bleibt_mit_Fehlermeldung_offen()
    {
        using var viewModel = new KanalOeffnenViewModel(_aufloeser, NullLogger<KanalOeffnenViewModel>.Instance) { Eingabe = "niemand" };
        bool? ergebnis = null;
        viewModel.SchliessenAngefordert += (_, e) => ergebnis = e;

        await viewModel.OeffnenCommand.ExecuteAsync(null);

        Assert.Null(ergebnis);
        Assert.Equal("Einen Kanal „niemand“ gibt es nicht.", viewModel.Fehler);

        viewModel.Eingabe = "niemand2";
        Assert.Null(viewModel.Fehler);
    }

    [Fact]
    public void Leere_Eingabe_laesst_sich_nicht_oeffnen()
    {
        using var viewModel = new KanalOeffnenViewModel(_aufloeser, NullLogger<KanalOeffnenViewModel>.Instance) { Eingabe = "  " };

        Assert.False(viewModel.OeffnenCommand.CanExecute(null));
    }
}
