using System.Windows;
using Cavea.App.Anmeldung;
using Cavea.App.Chat;
using Cavea.App.Fluestern;
using Cavea.App.Hauptfenster;
using Cavea.App.Infrastruktur;
using Cavea.App.Kanaele;
using Cavea.App.Streams;
using Cavea.App.Tests.Hilfen;
using Cavea.App.Tracking;
using Cavea.App.Updates;
using Cavea.App.Web;
using Cavea.App.Yamtrack;
using Cavea.Core.Chat;
using Cavea.Core.Einstellungen;
using Cavea.Core.Tracking;
using Cavea.Core.Twitch;
using Cavea.Wiedergabe.Schattenplayer;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace Cavea.App.Tests.Hauptfenster;

public sealed class FensterlagePrueferTests
{
    private static readonly Rect Bildschirm = new(0, 0, 1920, 1080);

    [Fact]
    public void Sichtbare_Lage_wird_uebernommen()
    {
        var lage = new Fensterlage(100, 50, 1200, 800, false);

        Assert.Equal(lage, FensterlagePruefer.Anpassen(lage, Bildschirm));
    }

    [Fact]
    public void Lage_auf_einem_abgesteckten_Bildschirm_wird_verworfen() =>
        Assert.Null(FensterlagePruefer.Anpassen(new Fensterlage(3000, 100, 1200, 800, false), Bildschirm));

    [Fact]
    public void Zu_kleine_Fenster_bekommen_die_Mindestgroesse()
    {
        var angepasst = FensterlagePruefer.Anpassen(new Fensterlage(10, 10, 200, 100, true), Bildschirm);

        Assert.Equal(new Fensterlage(10, 10, FensterlagePruefer.MindestBreite, FensterlagePruefer.MindestHoehe, true), angepasst);
    }

    [Fact]
    public void Unsinnige_Werte_werden_verworfen() =>
        Assert.Null(FensterlagePruefer.Anpassen(new Fensterlage(double.NaN, 0, 800, 600, false), Bildschirm));
}

public sealed class HauptViewModelTests : IAsyncDisposable
{
    private readonly FakeWiedergabeFabrik _fabrik = new();
    private readonly FakeEinstellungen _einstellungen = new();
    private readonly FakeLiveStatus _liveStatus = new();
    private readonly SofortUiThread _ui = new();
    private readonly FakeTimeProvider _zeit = new();
    private readonly IDialogDienst _dialoge = Substitute.For<IDialogDienst>();
    private readonly ITwitchAnmeldung _anmeldung = ChatUmgebung.AngemeldeteAnmeldung();
    private readonly IApiAnmeldung _apiAnmeldung = Substitute.For<IApiAnmeldung>();
    private readonly IWebProfil _webProfil = Substitute.For<IWebProfil>();
    private readonly ISchattenplayerVerwaltung _verwaltung = Substitute.For<ISchattenplayerVerwaltung>();
    private readonly IFluesterDienst _fluesterDienst = Substitute.For<IFluesterDienst>();
    private readonly ChatUmgebung _chat = new();
    private readonly FakeKanalliste _kanalliste = new(TestKanaele.A, TestKanaele.B);
    private readonly HauptViewModel _haupt;

    public HauptViewModelTests()
    {
        _verwaltung.Status.Returns([]);
        var planer = Substitute.For<ITrackingPlaner>();
        planer.Planen(Arg.Any<TrackingLage>()).Returns(TrackingZuteilung.Leer);

        var vorrang = new SessionVorrang(NullLogger<SessionVorrang>.Instance);
        var kanalliste = _kanalliste;
        var streams = new StreamBereichViewModel(_fabrik, new FakeMpvFensterFabrik(), _einstellungen, _liveStatus, vorrang, _dialoge, _ui,
            TimeProvider.System, NullLogger<StreamBereichViewModel>.Instance);
        var chat = _chat.Bereich();
        var seitenleiste = new SeitenleisteViewModel(kanalliste, _liveStatus, streams, _dialoge, _anmeldung, _apiAnmeldung, Substitute.For<IProfilbilder>(),
            new FakeBildCache(), _einstellungen, _ui,
            TimeProvider.System, NullLogger<SeitenleisteViewModel>.Instance);
        var tracking = new TrackingKoordinator(streams, vorrang, kanalliste, _liveStatus, _einstellungen, planer, _verwaltung, _ui,
            NullLogger<TrackingKoordinator>.Instance);
        var fluestern = new FluesternViewModel(_fluesterDienst, _ui, NullLogger<FluesternViewModel>.Instance);
        var web = new WebAnmeldungsStatus(_webProfil, _dialoge, NullLogger<WebAnmeldungsStatus>.Instance);
        var yamtrack = new YamtrackKoordinator(streams, _liveStatus, FakeYamtrack.Scrobbler(), _ui, NullLogger<YamtrackKoordinator>.Instance);
        var autostart = new AutostartKoordinator(streams, kanalliste, _liveStatus, _einstellungen, _ui, NullLogger<AutostartKoordinator>.Instance);
        _haupt = new HauptViewModel(streams, chat, seitenleiste, tracking, yamtrack, autostart, fluestern, web,
            new UpdateHinweisViewModel(FakeUpdates.Dienst(), _ui, _dialoge, NullLogger<UpdateHinweisViewModel>.Instance), _apiAnmeldung, _anmeldung, _fabrik, _dialoge,
            _einstellungen, _ui, _zeit, NullLogger<HauptViewModel>.Instance);
        _haupt.Starten();
    }

    public async ValueTask DisposeAsync()
    {
        // Wie beim echten Herunterfahren: erst das UI-Gebundene, dann was sonst der Container freigibt.
        await _haupt.BeendenAsync(null);
        await _haupt.DisposeAsync();
        _haupt.Chat.Dispose();
        _haupt.Seitenleiste.Dispose();
        _haupt.Fluestern.Dispose();
        _haupt.Tracking.Dispose();
    }

    [Fact]
    public async Task Autostart_laeuft_mit_dem_Hauptfenster_und_endet_mit_ihm()
    {
        await _kanalliste.AutostartSetzenAsync(TestKanaele.A.Id, true, CancellationToken.None);
        await _kanalliste.AutostartSetzenAsync(TestKanaele.B.Id, true, CancellationToken.None);
        _liveStatus.Offline(TestKanaele.A.Id);
        _liveStatus.Offline(TestKanaele.B.Id);

        _liveStatus.Live(TestKanaele.A.Id);
        Assert.Equal(TestKanaele.A, Assert.Single(_haupt.Streams.AlleStreams).Kanal);

        await _haupt.BeendenAsync(null);
        _liveStatus.Live(TestKanaele.B.Id);
        Assert.Empty(_haupt.Streams.AlleStreams);
    }

    [Fact]
    public void Chat_folgt_dem_Stream_im_Vordergrund_und_der_ausgewaehlten_Kachel()
    {
        _haupt.Streams.Oeffnen(TestKanaele.A);
        _haupt.Streams.Oeffnen(TestKanaele.B);
        Assert.Equal(TestKanaele.B, _haupt.Chat.AktiverTab!.Kanal);

        _haupt.Streams.AktiverTab = _haupt.Streams.Tabs[0];
        Assert.Equal(TestKanaele.A, _haupt.Chat.AktiverTab!.Kanal);

        _haupt.Streams.Zusammenziehen(_haupt.Streams.Tabs[1], _haupt.Streams.Tabs[0]);
        _haupt.Streams.Auswaehlen(_haupt.Streams.Tabs[0].Streams[1]);
        Assert.Equal(TestKanaele.B, _haupt.Chat.AktiverTab!.Kanal);
    }

    [Fact]
    public void Der_Stream_folgt_nie_dem_Chat()
    {
        _haupt.Streams.Oeffnen(TestKanaele.A);
        _haupt.Streams.Oeffnen(TestKanaele.B);

        _haupt.Chat.AktiverTab = _haupt.Chat.Tabs[0];

        Assert.Equal(TestKanaele.B, _haupt.Streams.VordergrundStream!.Kanal);
    }

    [Fact]
    public void Geschlossener_Stream_schliesst_seinen_mitgeoeffneten_Chat()
    {
        _haupt.Streams.Oeffnen(TestKanaele.A);

        _haupt.Streams.TabSchliessen(_haupt.Streams.Tabs[0]);

        Assert.Empty(_haupt.Chat.Tabs);
    }

    [Fact]
    public void Kanal_oeffnen_ueber_Dialog()
    {
        _dialoge.KanalAbfragen(Arg.Any<string>(), Arg.Any<string>()).Returns(TestKanaele.C);

        _haupt.Streams.KanalOeffnenCommand.Execute(null);

        Assert.Equal(TestKanaele.C, _haupt.Streams.VordergrundStream!.Kanal);
    }

    [Fact]
    public void Wiedergabeproblem_wird_als_Leiste_gemeldet_und_erneut_geprueft()
    {
        Assert.Null(_haupt.WiedergabeProblem);

        _fabrik.Problem = "Streamlink wurde nicht gefunden.";
        _haupt.WiedergabePruefenCommand.Execute(null);

        Assert.Equal("Streamlink wurde nicht gefunden.", _haupt.WiedergabeProblem);
    }

    [Fact]
    public async Task Kanalpunkte_brauchen_zuerst_die_Web_Anmeldung()
    {
        _webProfil.IstBeiTwitchAngemeldetAsync().Returns(false, true);
        _dialoge.WebAnmeldungZeigen().Returns(true);
        _haupt.Streams.Oeffnen(TestKanaele.A);

        _haupt.Streams.Tabs[0].Streams[0].KanalpunkteCommand.Execute(null);
        await Task.Yield();

        Received.InOrder(() =>
        {
            _dialoge.WebAnmeldungZeigen();
            _dialoge.KanalpunkteZeigen(TestKanaele.A);
        });
    }

    [Fact]
    public void Ungelesene_Whispers_stehen_in_der_Titelleiste()
    {
        Assert.Equal("Cavea", _haupt.Fenstertitel);

        _fluesterDienst.Empfangen += Raise.Event<EventHandler<Fluesternachricht>>(_fluesterDienst,
            new Fluesternachricht("1", Chatdaten.Nutzer("beta"), Chatdaten.Nutzer("ich"), "Hi", Chatdaten.Zeit, false));

        Assert.Equal("Cavea – 1 ungelesene Flüsternachricht", _haupt.Fenstertitel);
    }

    [Fact]
    public void Statusleiste_zeigt_die_API_Anmeldung()
    {
        Assert.True(_haupt.IstApiAngemeldet);
        Assert.Equal("Angemeldet als Ich", _haupt.AnmeldungText);

        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgelaufen);
        _anmeldung.ZugangGeaendert += Raise.Event();

        Assert.False(_haupt.IstApiAngemeldet);
        Assert.Equal("Anmeldung abgelaufen", _haupt.AnmeldungText);
    }

    [Fact]
    public async Task Anmelden_in_der_Statusleiste_oeffnet_die_API_Anmeldung()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _anmeldung.ZugangGeaendert += Raise.Event();

        await _haupt.ApiAnmeldenCommand.ExecuteAsync(null);

        await _apiAnmeldung.Received(1).AnmeldenAsync();
    }

    [Fact]
    public void Fensterlage_wird_erst_gespeichert_wenn_das_Fenster_ruht()
    {
        var erste = new Fensterlage(10, 20, 1000, 700, false);
        var zweite = new Fensterlage(30, 40, 1000, 700, false);

        _haupt.FensterlageGeaendert(erste);
        _zeit.Advance(TimeSpan.FromSeconds(1));
        _haupt.FensterlageGeaendert(zweite);
        _zeit.Advance(HauptViewModel.FensterlageVerzoegerung - TimeSpan.FromMilliseconds(100));
        Assert.Null(_einstellungen.Aktuell.Fenster);

        _zeit.Advance(TimeSpan.FromMilliseconds(200));

        Assert.Equal(zweite, _einstellungen.Aktuell.Fenster);
        Assert.Equal(1, _einstellungen.AnzahlAenderungen);
    }

    [Fact]
    public async Task Nach_dem_Beenden_wird_keine_Fensterlage_mehr_nachgespeichert()
    {
        _haupt.FensterlageGeaendert(new Fensterlage(10, 20, 1000, 700, false));
        var letzte = new Fensterlage(50, 60, 900, 600, true);

        await _haupt.BeendenAsync(letzte);
        _zeit.Advance(HauptViewModel.FensterlageVerzoegerung * 2);

        Assert.Equal(letzte, _einstellungen.Aktuell.Fenster);
        Assert.Equal(1, _einstellungen.AnzahlAenderungen);
    }

    [Fact]
    public async Task Beenden_speichert_die_Fensterlage_und_gibt_alles_frei()
    {
        _haupt.Streams.Oeffnen(TestKanaele.A);
        var lage = new Fensterlage(10, 20, 1000, 700, true);

        await _haupt.BeendenAsync(lage);

        Assert.Equal(lage, _einstellungen.Aktuell.Fenster);
        Assert.True(_fabrik.Fuer(TestKanaele.A.Id).Entsorgt);
        await _verwaltung.Received(1).DisposeAsync();

        await _haupt.DisposeAsync();
        await _verwaltung.Received(1).DisposeAsync();
    }

    [Fact]
    public async Task DisposeAsync_des_Containers_ruehrt_nichts_UI_Gebundenes_an()
    {
        _haupt.Streams.Oeffnen(TestKanaele.A);

        // Wie der Container beim Beenden: auf einem Pool-Thread und ohne vorheriges BeendenAsync.
        await Task.Run(async () => await _haupt.DisposeAsync(), TestContext.Current.CancellationToken);

        Assert.False(_fabrik.Fuer(TestKanaele.A.Id).Entsorgt);
        await _verwaltung.DidNotReceive().DisposeAsync();

        // Danach folgt der Chat dem Vordergrund nicht mehr: Die Ereignisse sind gelöst.
        _haupt.Streams.Oeffnen(TestKanaele.B);
        Assert.Equal(TestKanaele.A, _haupt.Chat.AktiverTab?.Kanal);
    }
}
