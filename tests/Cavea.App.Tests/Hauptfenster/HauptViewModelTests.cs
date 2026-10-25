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
using Cavea.App.Web;
using Cavea.Core.Chat;
using Cavea.Core.Einstellungen;
using Cavea.Core.Tracking;
using Cavea.Core.Twitch;
using Cavea.Wiedergabe.Schattenplayer;
using Microsoft.Extensions.Logging.Abstractions;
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

public sealed class HauptViewModelTests
{
    private readonly FakeWiedergabeFabrik _fabrik = new();
    private readonly FakeEinstellungen _einstellungen = new();
    private readonly FakeLiveStatus _liveStatus = new();
    private readonly SofortUiThread _ui = new();
    private readonly IDialogDienst _dialoge = Substitute.For<IDialogDienst>();
    private readonly ITwitchAnmeldung _anmeldung = Substitute.For<ITwitchAnmeldung>();
    private readonly IWebProfil _webProfil = Substitute.For<IWebProfil>();
    private readonly ISchattenplayerVerwaltung _verwaltung = Substitute.For<ISchattenplayerVerwaltung>();
    private readonly IFluesterDienst _fluesterDienst = Substitute.For<IFluesterDienst>();
    private readonly ChatUmgebung _chat = new();
    private readonly HauptViewModel _haupt;

    public HauptViewModelTests()
    {
        _verwaltung.Status.Returns([]);
        var planer = Substitute.For<ITrackingPlaner>();
        planer.Planen(Arg.Any<TrackingLage>()).Returns(TrackingZuteilung.Leer);
        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _anmeldung.Zugang.Returns(new TwitchZugang("t", null, DateTimeOffset.MaxValue, [], "1", "ich", "Ich"));

        var vorrang = new SessionVorrang();
        var kanalliste = new FakeKanalliste();
        var streams = new StreamBereichViewModel(_fabrik, new FakeMpvFensterFabrik(), _einstellungen, _liveStatus, vorrang, _dialoge, _ui,
            NullLogger<StreamBereichViewModel>.Instance);
        var chat = _chat.Bereich();
        var seitenleiste = new SeitenleisteViewModel(kanalliste, _liveStatus, streams, _dialoge, _ui, TimeProvider.System);
        var tracking = new TrackingKoordinator(streams, vorrang, kanalliste, _liveStatus, _einstellungen, planer, _verwaltung, _ui,
            NullLogger<TrackingKoordinator>.Instance);
        var fluestern = new FluesternViewModel(_fluesterDienst, _ui, NullLogger<FluesternViewModel>.Instance);
        var web = new WebAnmeldungsStatus(_webProfil, _dialoge, NullLogger<WebAnmeldungsStatus>.Instance);
        var koordinator = new AnmeldungsKoordinator(_anmeldung, _chat.Chat, _fluesterDienst, _dialoge, _ui, NullLogger<AnmeldungsKoordinator>.Instance);
        _haupt = new HauptViewModel(streams, chat, seitenleiste, tracking, fluestern, web, koordinator, _anmeldung, _fabrik, _dialoge, _einstellungen, _ui,
            NullLogger<HauptViewModel>.Instance);
        _haupt.Starten();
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

        _haupt.KanalOeffnenCommand.Execute(null);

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
}
