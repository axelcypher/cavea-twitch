using Cavea.App.Infrastruktur;
using Cavea.App.Streams;
using Cavea.App.Tests.Hilfen;
using Cavea.App.Tracking;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Core.Tracking;
using Cavea.Wiedergabe.Schattenplayer;
using Cavea.Wiedergabe.Stream;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cavea.App.Tests.Tracking;

public sealed class TrackingKoordinatorTests : IAsyncDisposable
{
    private readonly FakeWiedergabeFabrik _fabrik = new();
    private readonly FakeEinstellungen _einstellungen = new();
    private readonly FakeLiveStatus _liveStatus = new();
    private readonly FakeKanalliste _kanalliste = new(TestKanaele.C, TestKanaele.A, TestKanaele.B);
    private readonly SessionVorrang _vorrang = new(NullLogger<SessionVorrang>.Instance);
    private readonly ITrackingPlaner _planer = Substitute.For<ITrackingPlaner>();
    private readonly ISchattenplayerVerwaltung _verwaltung = Substitute.For<ISchattenplayerVerwaltung>();
    private readonly SofortUiThread _ui = new();
    private readonly StreamBereichViewModel _streams;
    private readonly TrackingKoordinator _koordinator;
    private readonly List<TrackingLage> _lagen = [];

    public TrackingKoordinatorTests()
    {
        _streams = new StreamBereichViewModel(
            _fabrik, new FakeMpvFensterFabrik(), _einstellungen, _liveStatus, _vorrang, Substitute.For<IDialogDienst>(), _ui,
            TimeProvider.System, NullLogger<StreamBereichViewModel>.Instance);
        _streams.Starten();
        _planer.Planen(Arg.Do<TrackingLage>(_lagen.Add)).Returns(TrackingZuteilung.Leer);
        _verwaltung.Status.Returns([]);
        _verwaltung.Aktiv.Returns(true);
        _koordinator = new TrackingKoordinator(
            _streams, _vorrang, _kanalliste, _liveStatus, _einstellungen, _planer, _verwaltung, _ui, NullLogger<TrackingKoordinator>.Instance);
    }

    public async ValueTask DisposeAsync()
    {
        _koordinator.Dispose();
        await _streams.DisposeAsync();
    }

    [Fact]
    public void Lage_enthaelt_offene_Streams_in_Tab_Reihenfolge_samt_Kacheln()
    {
        _streams.Oeffnen(TestKanaele.A);
        _streams.Oeffnen(TestKanaele.B);
        _streams.Oeffnen(TestKanaele.D);
        _streams.Zusammenziehen(_streams.Tabs[2], _streams.Tabs[0]);

        var lage = _koordinator.LageBauen();

        Assert.Equal([TestKanaele.A.Id, TestKanaele.D.Id, TestKanaele.B.Id], lage.OffeneKanaele);
    }

    [Fact]
    public void Vordergrund_ist_die_ausgewaehlte_Kachel()
    {
        _streams.Oeffnen(TestKanaele.A);
        _streams.Oeffnen(TestKanaele.B);
        _streams.Zusammenziehen(_streams.Tabs[1], _streams.Tabs[0]);
        _streams.Auswaehlen(_streams.Tabs[0].Streams[0]);

        Assert.Equal(TestKanaele.A.Id, _koordinator.LageBauen().VordergrundKanal);

        _streams.Auswaehlen(_streams.Tabs[0].Streams[1]);
        Assert.Equal(TestKanaele.B.Id, _koordinator.LageBauen().VordergrundKanal);
    }

    [Fact]
    public void Lage_uebernimmt_Einstellung_Vorrang_Rangfolge_und_Live_Kanaele()
    {
        _einstellungen.AendernAsync(e => e with { VordergrundPlatzAktiv = false }, CancellationToken.None);
        _streams.Oeffnen(TestKanaele.A);
        _streams.Oeffnen(TestKanaele.D);
        _vorrang.Umschalten(TestKanaele.A.Id);
        _liveStatus.Live(TestKanaele.A.Id);
        _liveStatus.Live(TestKanaele.C.Id);
        _liveStatus.Offline(TestKanaele.B.Id);
        _fabrik.Fuer(TestKanaele.D.Id).Melden(WiedergabeZustand.Spielt);

        var lage = _koordinator.LageBauen();

        Assert.False(lage.VordergrundPlatzAktiv);
        Assert.Equal(TestKanaele.A.Id, lage.SessionVorrang);
        Assert.Equal([TestKanaele.C.Id, TestKanaele.A.Id, TestKanaele.B.Id], lage.Rangfolge);
        Assert.Equal(new HashSet<string> { TestKanaele.A.Id, TestKanaele.C.Id, TestKanaele.D.Id }, lage.LiveKanaele);
    }

    [Fact]
    public void Jede_relevante_Aenderung_plant_neu_und_wendet_die_Zuteilung_mit_Kanalobjekten_an()
    {
        _koordinator.Starten();
        var zuteilung = new TrackingZuteilung(TestKanaele.A.Id, TestKanaele.B.Id);
        _planer.Planen(Arg.Any<TrackingLage>()).Returns(zuteilung);

        _streams.Oeffnen(TestKanaele.A);
        _streams.Oeffnen(TestKanaele.B);

        _verwaltung.Received().Anwenden(
            zuteilung,
            Arg.Is<IReadOnlyDictionary<string, Kanal>>(k => k.Count == 2 && k[TestKanaele.A.Id] == TestKanaele.A && k[TestKanaele.B.Id] == TestKanaele.B));
        Assert.Equal(zuteilung, _koordinator.Zuteilung);
    }

    [Fact]
    public void Unveraenderte_Zuteilung_wird_nicht_erneut_angewendet()
    {
        _koordinator.Starten();
        _verwaltung.ClearReceivedCalls();

        _liveStatus.Live(TestKanaele.C.Id);
        _liveStatus.Live(TestKanaele.C.Id, zuschauer: 200);

        _verwaltung.DidNotReceiveWithAnyArgs().Anwenden(default!, default!);
        Assert.Equal(3, _lagen.Count);
    }

    [Fact]
    public void Aenderungen_aus_Hintergrund_Threads_werden_gebuendelt_auf_dem_UI_Thread_geplant()
    {
        _koordinator.Starten();
        _ui.EinreihenZurueckhalten = true;
        var vorher = _lagen.Count;

        _liveStatus.Live(TestKanaele.A.Id);
        _kanalliste.EntfernenAsync(TestKanaele.B.Id, CancellationToken.None);
        _liveStatus.Live(TestKanaele.C.Id);
        Assert.Equal(vorher, _lagen.Count);

        _ui.AllesAbarbeiten();

        Assert.Equal(vorher + 1, _lagen.Count);
    }

    [Fact]
    public void Tracking_aktiv_steuert_die_Verwaltung()
    {
        _koordinator.Starten();

        _einstellungen.AendernAsync(e => e with { TrackingAktiv = false }, CancellationToken.None);

        _verwaltung.Received().Aktiv = false;
    }

    [Fact]
    public void Offene_Kanaele_ausserhalb_der_Kanalliste_werden_beobachtet_und_sofort_abgefragt()
    {
        _koordinator.Starten();

        _streams.Oeffnen(TestKanaele.A);
        _streams.Oeffnen(TestKanaele.D);

        Assert.Equal([TestKanaele.D.Id], _liveStatus.Beobachtet);
        Assert.Equal(1, _liveStatus.AnzahlAktualisieren);

        _streams.TabSchliessen(_streams.Tabs[1]);
        Assert.Empty(_liveStatus.Beobachtet);
    }

    [Fact]
    public void Statustext_und_Abzeichen_kommen_aus_dem_Schattenplayer_Status()
    {
        _streams.Oeffnen(TestKanaele.A);
        _streams.Oeffnen(TestKanaele.B);
        _verwaltung.Status.Returns(
        [
            new SchattenplayerStatus(TestKanaele.B, 2, SchattenplayerZustand.Startet, 0, null, null),
            new SchattenplayerStatus(TestKanaele.A, 1, SchattenplayerZustand.Zaehlt, 12, DateTimeOffset.UnixEpoch, null),
        ]);
        _koordinator.Starten();

        _verwaltung.StatusGeaendert += Raise.Event();

        Assert.Equal("Platz 1: Alpha – zählt (12 min) · Platz 2: Beta – startet", _koordinator.StatusText);
        var streamA = _streams.Tabs[0].Streams[0];
        Assert.Equal(1, streamA.TrackingPlatz);
        Assert.Equal("Platz 1 · zählt (12 min)", streamA.TrackingText);
        Assert.Equal(SchattenplayerZustand.Zaehlt, streamA.TrackingZustand);
    }

    [Fact]
    public void Ohne_aktives_Tracking_zeigt_die_Statusleiste_das_an()
    {
        _einstellungen.AendernAsync(e => e with { TrackingAktiv = false }, CancellationToken.None);

        _koordinator.Starten();

        _verwaltung.Received().Aktiv = false;
        Assert.Equal("Tracking aus", _koordinator.StatusText);
    }

    [Fact]
    public void Fehler_eines_Schattenplayers_wird_benannt() =>
        Assert.Equal(
            "Fehler: Seite lädt nicht",
            TrackingKoordinator.ZustandText(new SchattenplayerStatus(TestKanaele.A, 1, SchattenplayerZustand.Fehler, 0, null, "Seite lädt nicht")));

    [Fact]
    public async Task Freigeben_meldet_ab_und_gibt_die_Schattenplayer_genau_einmal_frei()
    {
        _koordinator.Starten();
        _verwaltung.ClearReceivedCalls();

        await _koordinator.SchattenplayerFreigebenAsync();
        await _koordinator.SchattenplayerFreigebenAsync();
        _streams.Oeffnen(TestKanaele.A);

        await _verwaltung.Received(1).DisposeAsync();
        _verwaltung.DidNotReceiveWithAnyArgs().Anwenden(default!, default!);
    }
}
