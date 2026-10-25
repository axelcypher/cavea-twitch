using Cavea.App.Infrastruktur;
using Cavea.App.Streams;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Wiedergabe.Stream;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace Cavea.App.Tests.Streams;

public sealed class StreamBereichViewModelTests : IAsyncDisposable
{
    private readonly FakeWiedergabeFabrik _fabrik = new();
    private readonly FakeMpvFensterFabrik _fensterFabrik = new();
    private readonly FakeEinstellungen _einstellungen = new(new Einstellungen { Lautstaerke = 60 });
    private readonly FakeLiveStatus _liveStatus = new();
    private readonly SessionVorrang _vorrang = new(NullLogger<SessionVorrang>.Instance);
    private readonly IDialogDienst _dialoge = Substitute.For<IDialogDienst>();
    private readonly FakeTimeProvider _zeit = new();
    private readonly StreamBereichViewModel _bereich;

    public StreamBereichViewModelTests()
    {
        _bereich = new StreamBereichViewModel(
            _fabrik, _fensterFabrik, _einstellungen, _liveStatus, _vorrang, _dialoge, new SofortUiThread(), _zeit, NullLogger<StreamBereichViewModel>.Instance);
        _bereich.Starten();
    }

    public ValueTask DisposeAsync() => _bereich.DisposeAsync();

    [Fact]
    public void Oeffnen_legt_Tab_an_aktiviert_ihn_und_startet_die_Wiedergabe_einmal_mit_dem_eigenen_Fenster()
    {
        _bereich.Oeffnen(TestKanaele.A);

        var tab = Assert.Single(_bereich.Tabs);
        Assert.Same(tab, _bereich.AktiverTab);
        var stream = Assert.Single(tab.Streams);
        var wiedergabe = _fabrik.Fuer(TestKanaele.A.Id);
        Assert.Same(Assert.Single(_fensterFabrik.Erzeugt), Assert.Single(wiedergabe.GestartetMit));
        Assert.Same(FensterVon(stream), stream.Fenster);
        Assert.Equal(60, wiedergabe.Lautstaerke);
        Assert.False(wiedergabe.Stumm);
    }

    [Fact]
    public void Oeffnen_eines_offenen_Kanals_aktiviert_den_vorhandenen_Tab_statt_einen_neuen_anzulegen()
    {
        _bereich.Oeffnen(TestKanaele.A);
        _bereich.Oeffnen(TestKanaele.B);

        _bereich.Oeffnen(TestKanaele.A);

        Assert.Equal(2, _bereich.Tabs.Count);
        Assert.Same(_bereich.Tabs[0], _bereich.AktiverTab);
        Assert.Single(_fabrik.Erzeugt, w => w.Kanal.Id == TestKanaele.A.Id);
    }

    [Fact]
    public void Oeffnen_eines_Kanals_im_Multiview_aktiviert_den_Tab_und_waehlt_seine_Kachel()
    {
        var multiview = MultiviewAus(TestKanaele.A, TestKanaele.B);
        _bereich.Oeffnen(TestKanaele.C);

        _bereich.Oeffnen(TestKanaele.B);

        Assert.Same(multiview, _bereich.AktiverTab);
        Assert.Equal(TestKanaele.B, multiview.AusgewaehlterStream!.Kanal);
    }

    [Fact]
    public void Zusammenziehen_haengt_die_Streams_um_ohne_Fenster_oder_Wiedergabe_neu_zu_erzeugen()
    {
        _bereich.Oeffnen(TestKanaele.A);
        _bereich.Oeffnen(TestKanaele.B);
        var (ziel, quelle) = (_bereich.Tabs[0], _bereich.Tabs[1]);
        var streamB = quelle.Streams[0];
        var fensterB = FensterVon(streamB);

        _bereich.Zusammenziehen(quelle, ziel);

        Assert.Single(_bereich.Tabs);
        Assert.Same(ziel, _bereich.AktiverTab);
        Assert.True(ziel.IstMultiview);
        Assert.Equal([TestKanaele.A, TestKanaele.B], ziel.Streams.Select(s => s.Kanal));
        Assert.Same(fensterB, streamB.Fenster);
        Assert.Equal(2, _fensterFabrik.Erzeugt.Count);
        Assert.All(_fabrik.Erzeugt, w => Assert.Single(w.GestartetMit));
        Assert.All(ziel.Streams, s => Assert.True(s.IstImMultiview));
    }

    [Fact]
    public void Zusammenziehen_behaelt_Ton_und_Auswahl_des_Streams_im_Vordergrund()
    {
        _bereich.Oeffnen(TestKanaele.A);
        _bereich.Oeffnen(TestKanaele.B);

        _bereich.Zusammenziehen(_bereich.Tabs[1], _bereich.Tabs[0]);

        var tab = _bereich.AktiverTab!;
        Assert.Equal(TestKanaele.B, tab.AusgewaehlterStream!.Kanal);
        Assert.False(_fabrik.Fuer(TestKanaele.B.Id).Stumm);
        Assert.True(_fabrik.Fuer(TestKanaele.A.Id).Stumm);
    }

    [Fact]
    public void Multiview_Ziele_im_Kontextmenue_ziehen_den_Tab_auf_das_gewaehlte_Ziel()
    {
        _bereich.Oeffnen(TestKanaele.A);
        _bereich.Oeffnen(TestKanaele.B);
        _bereich.Oeffnen(TestKanaele.C);
        var tabC = _bereich.Tabs[2];

        var ziel = Assert.Single(tabC.MultiviewZiele, z => z.Titel == "Alpha");
        ziel.Befehl.Execute(null);

        Assert.Equal(2, _bereich.Tabs.Count);
        Assert.Equal([TestKanaele.A, TestKanaele.C], _bereich.Tabs[0].Streams.Select(s => s.Kanal));
        Assert.Equal(TestKanaele.C, _bereich.AktiverTab!.AusgewaehlterStream!.Kanal);
    }

    [Fact]
    public void Loesen_macht_aus_der_Kachel_wieder_einen_eigenen_Tab_mit_demselben_Fenster()
    {
        var multiview = MultiviewAus(TestKanaele.A, TestKanaele.B);
        var streamB = multiview.Streams[1];
        var fensterB = FensterVon(streamB);

        _bereich.Loesen(streamB);

        Assert.Equal(2, _bereich.Tabs.Count);
        Assert.False(multiview.IstMultiview);
        Assert.Same(_bereich.Tabs[1], _bereich.AktiverTab);
        Assert.Same(streamB, Assert.Single(_bereich.Tabs[1].Streams));
        Assert.Same(fensterB, streamB.Fenster);
        Assert.False(streamB.IstImMultiview);
        Assert.Single(_fabrik.Fuer(TestKanaele.B.Id).GestartetMit);
        Assert.False(_fabrik.Fuer(TestKanaele.B.Id).Entsorgt);
    }

    [Fact]
    public void Tab_schliessen_gibt_Wiedergabe_und_Fenster_frei_und_aktiviert_den_Nachbarn()
    {
        _bereich.Oeffnen(TestKanaele.A);
        _bereich.Oeffnen(TestKanaele.B);
        _bereich.Oeffnen(TestKanaele.C);
        var geschlossen = new List<Kanal>();
        _bereich.StreamGeschlossen += (_, k) => geschlossen.Add(k);
        var fensterB = FensterVon(_bereich.Tabs[1].Streams[0]);
        _bereich.AktiverTab = _bereich.Tabs[1];

        _bereich.TabSchliessen(_bereich.Tabs[1]);

        Assert.Equal([TestKanaele.A, TestKanaele.C], _bereich.Tabs.Select(t => t.Streams[0].Kanal));
        Assert.Same(_bereich.Tabs[1], _bereich.AktiverTab);
        Assert.True(_fabrik.Fuer(TestKanaele.B.Id).Entsorgt);
        Assert.True(fensterB.Entsorgt);
        Assert.False(fensterB.HatAbonnenten);
        Assert.Equal([TestKanaele.B], geschlossen);
    }

    [Fact]
    public void Kachel_schliessen_laesst_den_Rest_des_Multiviews_stehen()
    {
        var multiview = MultiviewAus(TestKanaele.A, TestKanaele.B, TestKanaele.C);

        _bereich.StreamSchliessen(multiview.Streams[1]);

        Assert.Single(_bereich.Tabs);
        Assert.Equal([TestKanaele.A, TestKanaele.C], multiview.Streams.Select(s => s.Kanal));
        Assert.True(_fabrik.Fuer(TestKanaele.B.Id).Entsorgt);
        Assert.False(_fabrik.Fuer(TestKanaele.A.Id).Entsorgt);
    }

    [Fact]
    public void Letzte_Kachel_schliessen_schliesst_den_Tab_und_beendet_das_Vollbild()
    {
        _bereich.Oeffnen(TestKanaele.A);
        _bereich.IstVollbild = true;

        _bereich.StreamSchliessen(_bereich.Tabs[0].Streams[0]);

        Assert.Empty(_bereich.Tabs);
        Assert.Null(_bereich.AktiverTab);
        Assert.False(_bereich.IstVollbild);
        Assert.False(_bereich.HatTabs);
    }

    [Fact]
    public void Nur_die_ausgewaehlte_Kachel_des_Vordergrunds_hat_Ton()
    {
        var multiview = MultiviewAus(TestKanaele.A, TestKanaele.B, TestKanaele.C);
        _bereich.Oeffnen(TestKanaele.D);
        _bereich.AktiverTab = multiview;

        _bereich.Auswaehlen(multiview.Streams[2]);

        Assert.True(_fabrik.Fuer(TestKanaele.A.Id).Stumm);
        Assert.True(_fabrik.Fuer(TestKanaele.B.Id).Stumm);
        Assert.False(_fabrik.Fuer(TestKanaele.C.Id).Stumm);
        Assert.True(_fabrik.Fuer(TestKanaele.D.Id).Stumm);
        Assert.True(multiview.Streams[2].IstAusgewaehlt);
        Assert.False(multiview.Streams[0].IstAusgewaehlt);
    }

    [Fact]
    public void Klick_ins_Bild_waehlt_die_Kachel_aus()
    {
        var multiview = MultiviewAus(TestKanaele.A, TestKanaele.B);
        var fensterA = FensterVon(multiview.Streams[0]);
        multiview.AusgewaehlterStream = multiview.Streams[1];

        fensterA.Klicken();

        Assert.Same(multiview.Streams[0], multiview.AusgewaehlterStream);
        Assert.False(_fabrik.Fuer(TestKanaele.A.Id).Stumm);
        Assert.True(_fabrik.Fuer(TestKanaele.B.Id).Stumm);
    }

    [Fact]
    public void Nutzerstumm_bleibt_auch_fuer_den_hoerbaren_Stream_stumm()
    {
        _bereich.Oeffnen(TestKanaele.A);
        var stream = _bereich.Tabs[0].Streams[0];

        _bereich.StummUmschaltenCommand.Execute(null);

        Assert.True(stream.IstStumm);
        Assert.True(_fabrik.Fuer(TestKanaele.A.Id).Stumm);

        stream.StummUmschaltenCommand.Execute(null);
        Assert.False(_fabrik.Fuer(TestKanaele.A.Id).Stumm);
    }

    [Fact]
    public void Doppelklick_macht_eine_kleine_Kachel_zum_Fokus_und_auf_dem_Fokus_Vollbild()
    {
        var multiview = MultiviewAus(TestKanaele.A, TestKanaele.B);
        var streamB = multiview.Streams[1];

        FensterVon(streamB).Doppelklicken();

        Assert.Same(streamB, multiview.FokusStream);
        Assert.Same(streamB, multiview.AusgewaehlterStream);
        Assert.True(streamB.IstFokus);
        Assert.False(_bereich.IstVollbild);

        FensterVon(streamB).Doppelklicken();

        Assert.True(_bereich.IstVollbild);
    }

    [Fact]
    public void Doppelklick_im_Raster_schaltet_direkt_das_Vollbild()
    {
        var multiview = MultiviewAus(TestKanaele.A, TestKanaele.B);
        multiview.Layout = MultiviewLayout.Raster;

        _bereich.Doppelklick(multiview.Streams[1]);

        Assert.True(_bereich.IstVollbild);
        Assert.Same(multiview.Streams[1], multiview.AusgewaehlterStream);
    }

    [Fact]
    public void Vordergrund_aendert_sich_mit_Tabwechsel_und_Kachelauswahl()
    {
        var multiview = MultiviewAus(TestKanaele.A, TestKanaele.B);
        _bereich.Oeffnen(TestKanaele.C);
        var meldungen = 0;
        _bereich.VordergrundGeaendert += (_, _) => meldungen++;

        _bereich.AktiverTab = multiview;
        Assert.Equal(TestKanaele.A, _bereich.VordergrundStream!.Kanal);

        _bereich.Auswaehlen(multiview.Streams[1]);
        Assert.Equal(TestKanaele.B, _bereich.VordergrundStream!.Kanal);
        Assert.Equal(2, meldungen);
    }

    [Fact]
    public void Strg_Tab_geht_reihum_durch_die_Tabs()
    {
        _bereich.Oeffnen(TestKanaele.A);
        _bereich.Oeffnen(TestKanaele.B);
        _bereich.Oeffnen(TestKanaele.C);

        _bereich.NaechsterTabCommand.Execute(null);
        Assert.Same(_bereich.Tabs[0], _bereich.AktiverTab);

        _bereich.VorherigerTabCommand.Execute(null);
        Assert.Same(_bereich.Tabs[2], _bereich.AktiverTab);
    }

    [Fact]
    public void Tab_verschieben_aendert_die_Reihenfolge()
    {
        _bereich.Oeffnen(TestKanaele.A);
        _bereich.Oeffnen(TestKanaele.B);
        _bereich.Oeffnen(TestKanaele.C);

        _bereich.TabVerschieben(_bereich.Tabs[2], 0);

        Assert.Equal([TestKanaele.C, TestKanaele.A, TestKanaele.B], _bereich.Tabs.Select(t => t.Streams[0].Kanal));
    }

    [Fact]
    public void Anheften_setzt_den_Session_Vorrang_und_Schliessen_gibt_ihn_frei()
    {
        _bereich.Oeffnen(TestKanaele.A);
        var stream = _bereich.Tabs[0].Streams[0];

        stream.AnheftenCommand.Execute(null);

        Assert.Equal(TestKanaele.A.Id, _vorrang.KanalId);
        Assert.True(stream.IstAngeheftet);

        _bereich.TabSchliessen(_bereich.Tabs[0]);
        Assert.Null(_vorrang.KanalId);
    }

    [Fact]
    public void Wiedergabezustand_kommt_im_ViewModel_an()
    {
        _bereich.Oeffnen(TestKanaele.A);
        var stream = _bereich.Tabs[0].Streams[0];
        var wiedergabe = _fabrik.Fuer(TestKanaele.A.Id);
        var geaendert = 0;
        _bereich.StreamsGeaendert += (_, _) => geaendert++;

        wiedergabe.Melden(WiedergabeZustand.Spielt, qualitaeten: ["720p60", "best"]);

        Assert.True(stream.ZeigtBild);
        Assert.Equal("Live", stream.ZustandText);
        Assert.Equal(["720p60", "best"], stream.Qualitaeten);
        Assert.Equal("best", stream.GewaehlteQualitaet);
        Assert.Equal(1, geaendert);

        wiedergabe.Melden(WiedergabeZustand.Fehler, "Streamlink ist abgestürzt.");
        Assert.True(stream.IstGestoert);
        Assert.Equal("Streamlink ist abgestürzt.", stream.ZustandText);
    }

    [Fact]
    public void Qualitaet_waehlen_setzt_sie_an_der_Wiedergabe()
    {
        _bereich.Oeffnen(TestKanaele.A);
        var stream = _bereich.Tabs[0].Streams[0];
        _fabrik.Fuer(TestKanaele.A.Id).Melden(WiedergabeZustand.Spielt, qualitaeten: ["720p60", "best"]);

        stream.GewaehlteQualitaet = "720p60";

        Assert.Equal(["720p60"], _fabrik.Fuer(TestKanaele.A.Id).GesetzteQualitaeten);
    }

    [Fact]
    public void Live_Status_erscheint_am_Stream()
    {
        _bereich.Oeffnen(TestKanaele.A);

        _liveStatus.Live(TestKanaele.A.Id, "Großes Turnier", "Schach", 12345);

        Assert.Equal("Großes Turnier · Schach · 12.345 Zuschauer", _bereich.Tabs[0].Streams[0].LiveText);
    }

    [Fact]
    public async Task Freigeben_beendet_alle_Wiedergaben()
    {
        MultiviewAus(TestKanaele.A, TestKanaele.B);
        _bereich.Oeffnen(TestKanaele.C);

        await _bereich.DisposeAsync();

        Assert.All(_fabrik.Erzeugt, w => Assert.True(w.Entsorgt));
        Assert.Empty(_bereich.Tabs);
    }

    [Fact]
    public void Aktiven_mittleren_Tab_schliessen_aktiviert_den_rechten_Nachbarn_mit_genau_einem_hoerbaren_Stream()
    {
        _bereich.Oeffnen(TestKanaele.A);
        _bereich.Oeffnen(TestKanaele.B);
        _bereich.Oeffnen(TestKanaele.C);
        _bereich.AktiverTab = _bereich.Tabs[1];
        var vordergrundMeldungen = 0;
        _bereich.VordergrundGeaendert += (_, _) => vordergrundMeldungen++;

        _bereich.TabSchliessen(_bereich.Tabs[1]);

        Assert.True(_bereich.HatTabs);
        Assert.Same(_bereich.Tabs[1], _bereich.AktiverTab);
        Assert.Equal(TestKanaele.C, _bereich.VordergrundStream!.Kanal);
        Assert.Single(_bereich.AlleStreams, s => s.IstHoerbar);
        Assert.Single(_fabrik.Erzeugt, w => !w.Stumm && !w.Entsorgt);
        Assert.True(_bereich.Tabs[1].IstAktiv);
        Assert.Equal(1, vordergrundMeldungen);
    }

    [Fact]
    public void Aktiven_letzten_Tab_schliessen_aktiviert_den_linken_Nachbarn()
    {
        _bereich.Oeffnen(TestKanaele.A);
        _bereich.Oeffnen(TestKanaele.B);

        _bereich.TabSchliessen(_bereich.Tabs[1]);

        Assert.Same(_bereich.Tabs[0], _bereich.AktiverTab);
        Assert.Equal(TestKanaele.A, _bereich.VordergrundStream!.Kanal);
        Assert.False(_fabrik.Fuer(TestKanaele.A.Id).Stumm);
    }

    [Fact]
    public void Nur_der_Vordergrund_ist_sichtbar_Hintergrund_Tabs_dekodieren_kein_Bild()
    {
        _bereich.Oeffnen(TestKanaele.A);
        _bereich.Oeffnen(TestKanaele.B);

        Assert.False(_fabrik.Fuer(TestKanaele.A.Id).Sichtbar);
        Assert.True(_fabrik.Fuer(TestKanaele.B.Id).Sichtbar);

        _bereich.AktiverTab = _bereich.Tabs[0];

        Assert.True(_fabrik.Fuer(TestKanaele.A.Id).Sichtbar);
        Assert.False(_fabrik.Fuer(TestKanaele.B.Id).Sichtbar);
    }

    [Fact]
    public void Alle_Kacheln_des_Multiviews_im_Vordergrund_sind_sichtbar()
    {
        var multiview = MultiviewAus(TestKanaele.A, TestKanaele.B);
        _bereich.AktiverTab = multiview;

        Assert.True(_fabrik.Fuer(TestKanaele.A.Id).Sichtbar);
        Assert.True(_fabrik.Fuer(TestKanaele.B.Id).Sichtbar);
    }

    [Fact]
    public void Offline_Stream_startet_neu_wenn_der_Kanal_live_geht()
    {
        _bereich.Oeffnen(TestKanaele.A);
        var wiedergabe = _fabrik.Fuer(TestKanaele.A.Id);
        _liveStatus.Offline(TestKanaele.A.Id);
        wiedergabe.Melden(WiedergabeZustand.Offline);
        Assert.Equal(0, wiedergabe.AnzahlNeustarts);

        _liveStatus.Live(TestKanaele.A.Id);

        Assert.Equal(1, wiedergabe.AnzahlNeustarts);
    }

    [Fact]
    public void Abriss_bei_durchgehend_live_startet_genau_einmal_neu()
    {
        _bereich.Oeffnen(TestKanaele.A);
        var wiedergabe = _fabrik.Fuer(TestKanaele.A.Id);
        _liveStatus.Live(TestKanaele.A.Id);
        wiedergabe.Melden(WiedergabeZustand.Spielt);

        // Streamlink meldet „offline“, Twitch führt den Kanal weiter als live.
        wiedergabe.Melden(WiedergabeZustand.Offline);
        Assert.Equal(1, wiedergabe.AnzahlNeustarts);

        // Die nächste Abfrage des Live-Status innerhalb der Frist startet nicht erneut.
        _zeit.Advance(StreamBereichViewModel.LiveNeustartAbstand - TimeSpan.FromSeconds(1));
        _liveStatus.Live(TestKanaele.A.Id, titel: "Neuer Titel");
        Assert.Equal(1, wiedergabe.AnzahlNeustarts);
    }

    [Fact]
    public void Nach_der_Frist_wird_bei_weiter_offline_wieder_neu_gestartet()
    {
        _bereich.Oeffnen(TestKanaele.A);
        var wiedergabe = _fabrik.Fuer(TestKanaele.A.Id);
        _liveStatus.Live(TestKanaele.A.Id);
        wiedergabe.Melden(WiedergabeZustand.Offline);
        Assert.Equal(1, wiedergabe.AnzahlNeustarts);

        _zeit.Advance(StreamBereichViewModel.LiveNeustartAbstand);
        _liveStatus.Live(TestKanaele.A.Id);

        Assert.Equal(2, wiedergabe.AnzahlNeustarts);
    }

    [Fact]
    public void Neustartfrist_gilt_je_Stream()
    {
        _bereich.Oeffnen(TestKanaele.A);
        _bereich.Oeffnen(TestKanaele.B);
        _liveStatus.Live(TestKanaele.A.Id);
        _liveStatus.Live(TestKanaele.B.Id);

        _fabrik.Fuer(TestKanaele.A.Id).Melden(WiedergabeZustand.Offline);
        _fabrik.Fuer(TestKanaele.B.Id).Melden(WiedergabeZustand.Offline);

        Assert.Equal(1, _fabrik.Fuer(TestKanaele.A.Id).AnzahlNeustarts);
        Assert.Equal(1, _fabrik.Fuer(TestKanaele.B.Id).AnzahlNeustarts);
    }

    [Fact]
    public void Kanal_oeffnen_fragt_nach_dem_Kanal_und_oeffnet_ihn()
    {
        _dialoge.KanalAbfragen(Arg.Any<string>(), Arg.Any<string>()).Returns(TestKanaele.C);

        _bereich.KanalOeffnenCommand.Execute(null);

        Assert.Equal(TestKanaele.C, _bereich.VordergrundStream!.Kanal);
    }

    [Theory]
    [InlineData(WiedergabeZustand.Spielt)]
    [InlineData(WiedergabeZustand.Fehler)]
    [InlineData(WiedergabeZustand.Puffert)]
    public void Live_gehen_laesst_laufende_oder_gestoerte_Wiedergaben_in_Ruhe(WiedergabeZustand zustand)
    {
        _bereich.Oeffnen(TestKanaele.A);
        var wiedergabe = _fabrik.Fuer(TestKanaele.A.Id);
        _liveStatus.Offline(TestKanaele.A.Id);
        wiedergabe.Melden(zustand);

        _liveStatus.Live(TestKanaele.A.Id);
        _zeit.Advance(StreamBereichViewModel.LiveNeustartAbstand * 2);
        _liveStatus.Live(TestKanaele.A.Id);

        Assert.Equal(0, wiedergabe.AnzahlNeustarts);
    }

    [Fact]
    public async Task Neues_Multiview_beginnt_mit_dem_Standardlayout_aus_den_Einstellungen()
    {
        await _einstellungen.AendernAsync(e => e with { StandardLayout = MultiviewLayout.Raster }, CancellationToken.None);
        _bereich.Oeffnen(TestKanaele.A);
        _bereich.Oeffnen(TestKanaele.B);

        _bereich.Zusammenziehen(_bereich.Tabs[1], _bereich.Tabs[0]);

        Assert.Equal(MultiviewLayout.Raster, _bereich.Tabs[0].Layout);
    }

    [Fact]
    public async Task Zweites_DisposeAsync_auf_einem_Pool_Thread_ruehrt_nichts_mehr_an()
    {
        _bereich.Oeffnen(TestKanaele.A);
        await _bereich.DisposeAsync();
        var aenderungen = 0;
        _bereich.PropertyChanged += (_, _) => aenderungen++;

        await Task.Run(async () => await _bereich.DisposeAsync(), TestContext.Current.CancellationToken);

        Assert.Equal(0, aenderungen);
        Assert.True(_fabrik.Fuer(TestKanaele.A.Id).Entsorgt);
    }

    private StreamTabViewModel MultiviewAus(params Kanal[] kanaele)
    {
        foreach (var kanal in kanaele)
            _bereich.Oeffnen(kanal);

        var ziel = _bereich.Tabs.First(t => t.Streams.Any(s => s.Kanal == kanaele[0]));
        foreach (var kanal in kanaele.Skip(1))
            _bereich.Zusammenziehen(_bereich.Tabs.First(t => t.Streams.Any(s => s.Kanal == kanal)), ziel);

        _bereich.ZumFokus(ziel.Streams[0]);
        return ziel;
    }

    private FakeMpvFenster FensterVon(StreamViewModel stream) =>
        (FakeMpvFenster)_fensterFabrik.Erzeugt[_fabrik.Erzeugt.FindIndex(w => w.Kanal.Id == stream.Kanal.Id)];
}
