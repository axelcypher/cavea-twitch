using Cavea.App.Infrastruktur;
using Cavea.App.Streams;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Einstellungen;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cavea.App.Tests.Streams;

public sealed class AutostartKoordinatorTests : IAsyncDisposable
{
    private readonly FakeWiedergabeFabrik _fabrik = new();
    private readonly FakeLiveStatus _liveStatus = new();
    private readonly FakeKanalliste _kanalliste = new(TestKanaele.A, TestKanaele.B, TestKanaele.C);
    private readonly FakeEinstellungen _einstellungen = new();
    private readonly IDialogDienst _dialoge = Substitute.For<IDialogDienst>();
    private readonly SofortUiThread _ui = new();
    private readonly StreamBereichViewModel _streams;
    private AutostartKoordinator _koordinator;

    public AutostartKoordinatorTests()
    {
        _streams = new StreamBereichViewModel(
            _fabrik, new FakeMpvFensterFabrik(), _einstellungen, _liveStatus, new SessionVorrang(NullLogger<SessionVorrang>.Instance),
            _dialoge, _ui, TimeProvider.System, NullLogger<StreamBereichViewModel>.Instance);
        _streams.Starten();
        _ = _kanalliste.AutostartSetzenAsync(TestKanaele.A.Id, true, CancellationToken.None);
        _koordinator = Bauen();
    }

    public async ValueTask DisposeAsync()
    {
        _koordinator.Dispose();
        await _streams.DisposeAsync();
    }

    [Fact]
    public void Kanal_mit_Autostart_geht_beim_Live_Gehen_als_stummer_Tab_im_Hintergrund_auf()
    {
        _streams.Oeffnen(TestKanaele.B);
        var vordergrund = _streams.AktiverTab;

        LiveGehen(TestKanaele.A.Id);

        Assert.Equal(2, _streams.Tabs.Count);
        Assert.Same(vordergrund, _streams.AktiverTab);
        var stream = Assert.Single(_streams.Tabs[1].Streams);
        Assert.Equal(TestKanaele.A, stream.Kanal);
        Assert.True(stream.IstStumm);
        var wiedergabe = _fabrik.Fuer(TestKanaele.A.Id);
        Assert.Single(wiedergabe.GestartetMit);
        Assert.True(wiedergabe.Stumm);
        Assert.False(wiedergabe.Sichtbar);
    }

    [Fact]
    public async Task Ohne_offenen_Tab_kommt_der_Autostart_nach_vorn_und_hat_Ton_wenn_er_nicht_stumm_starten_soll()
    {
        await _einstellungen.AendernAsync(e => e with { AutostartStumm = false }, CancellationToken.None);

        LiveGehen(TestKanaele.A.Id);

        var tab = Assert.Single(_streams.Tabs);
        Assert.Same(tab, _streams.AktiverTab);
        Assert.False(tab.Streams[0].IstStumm);
        var wiedergabe = _fabrik.Fuer(TestKanaele.A.Id);
        Assert.False(wiedergabe.Stumm);
        Assert.True(wiedergabe.Sichtbar);
    }

    [Fact]
    public void Wer_schon_live_ist_wenn_Cavea_es_zum_ersten_Mal_sieht_wird_nicht_geoeffnet()
    {
        _liveStatus.Live(TestKanaele.A.Id);
        _liveStatus.Offline(TestKanaele.B.Id);

        Assert.Empty(_streams.Tabs);
    }

    [Fact]
    public void Live_Status_vor_dem_Starten_ist_die_Ausgangslage()
    {
        _koordinator.Dispose();
        _liveStatus.Offline(TestKanaele.A.Id);
        _liveStatus.Live(TestKanaele.B.Id);
        _ = _kanalliste.AutostartSetzenAsync(TestKanaele.B.Id, true, CancellationToken.None);
        _koordinator = Bauen();

        _liveStatus.Live(TestKanaele.A.Id);

        // A war beim Starten bekannt offline und geht jetzt live; B lief schon.
        Assert.Equal([TestKanaele.A], _streams.AlleStreams.Select(s => s.Kanal));
    }

    [Fact]
    public void Kanal_ohne_Autostart_bleibt_zu()
    {
        LiveGehen(TestKanaele.B.Id);

        Assert.Empty(_streams.Tabs);
    }

    [Fact]
    public void Ein_schon_offener_Kanal_wird_nicht_doppelt_geoeffnet_und_behaelt_seinen_Ton()
    {
        _streams.Oeffnen(TestKanaele.A);

        LiveGehen(TestKanaele.A.Id);

        var stream = Assert.Single(_streams.AlleStreams);
        Assert.False(stream.IstStumm);
        Assert.Single(_fabrik.Erzeugt);
    }

    [Fact]
    public void Ein_geschlossener_Stream_bleibt_zu_solange_der_Kanal_live_bleibt_und_geht_beim_naechsten_Live_Gehen_wieder_auf()
    {
        LiveGehen(TestKanaele.A.Id);
        _streams.TabSchliessen(Assert.Single(_streams.Tabs));

        _liveStatus.Live(TestKanaele.B.Id);
        _liveStatus.Live(TestKanaele.A.Id, titel: "Neuer Titel");
        Assert.Empty(_streams.Tabs);

        LiveGehen(TestKanaele.A.Id);
        Assert.Equal(TestKanaele.A, Assert.Single(_streams.AlleStreams).Kanal);
    }

    [Fact]
    public void Ein_Stream_der_sich_nicht_oeffnen_laesst_zeigt_keinen_Dialog()
    {
        _fabrik.Fehler = new InvalidOperationException("libmpv fehlt");

        LiveGehen(TestKanaele.A.Id);

        Assert.Empty(_streams.Tabs);
        _dialoge.DidNotReceiveWithAnyArgs().Fehler(default!, default!);
    }

    [Fact]
    public void Nach_dem_Freigeben_oeffnet_nichts_mehr()
    {
        _koordinator.Dispose();

        LiveGehen(TestKanaele.A.Id);

        Assert.Empty(_streams.Tabs);
    }

    [Fact]
    public async Task Ein_freigegebener_Stream_Bereich_oeffnet_keinen_Autostart_mehr()
    {
        await _streams.DisposeAsync();

        _streams.AutomatischOeffnen(TestKanaele.A, stumm: true);

        Assert.Empty(_streams.Tabs);
        Assert.Empty(_fabrik.Erzeugt);
    }

    private AutostartKoordinator Bauen()
    {
        var koordinator = new AutostartKoordinator(_streams, _kanalliste, _liveStatus, _einstellungen, _ui, NullLogger<AutostartKoordinator>.Instance);
        koordinator.Starten();
        return koordinator;
    }

    private void LiveGehen(string kanalId)
    {
        _liveStatus.Offline(kanalId);
        _liveStatus.Live(kanalId);
    }
}
