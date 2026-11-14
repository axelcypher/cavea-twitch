using Cavea.App.Infrastruktur;
using Cavea.App.Streams;
using Cavea.App.Tests.Hilfen;
using Cavea.App.Yamtrack;
using Cavea.Core.Yamtrack;
using Cavea.Wiedergabe.Stream;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cavea.App.Tests.Yamtrack;

public sealed class YamtrackKoordinatorTests : IAsyncDisposable
{
    private readonly FakeWiedergabeFabrik _fabrik = new();
    private readonly FakeLiveStatus _liveStatus = new();
    private readonly SofortUiThread _ui = new();
    private readonly IYamtrackScrobbler _scrobbler = FakeYamtrack.Scrobbler(YamtrackZustand.Bereit, "Yamtrack: bereit");
    private readonly List<IReadOnlyList<Abspielstelle>> _staende = [];
    private readonly StreamBereichViewModel _streams;
    private readonly YamtrackKoordinator _koordinator;

    public YamtrackKoordinatorTests()
    {
        _streams = new StreamBereichViewModel(
            _fabrik, new FakeMpvFensterFabrik(), new FakeEinstellungen(), _liveStatus, new SessionVorrang(NullLogger<SessionVorrang>.Instance),
            Substitute.For<IDialogDienst>(), _ui, TimeProvider.System, NullLogger<StreamBereichViewModel>.Instance);
        _streams.Starten();
        _scrobbler.When(s => s.Abgleichen(Arg.Any<IReadOnlyList<Abspielstelle>>())).Do(aufruf => _staende.Add(aufruf.Arg<IReadOnlyList<Abspielstelle>>()));
        _koordinator = new YamtrackKoordinator(_streams, _liveStatus, _scrobbler, _ui, NullLogger<YamtrackKoordinator>.Instance);
        _koordinator.Starten();
    }

    public async ValueTask DisposeAsync()
    {
        _koordinator.Dispose();
        await _streams.DisposeAsync();
    }

    [Fact]
    public void Jeder_offene_Stream_ist_ein_eigener_Player_auch_im_Multiview()
    {
        _streams.Oeffnen(TestKanaele.A);
        _streams.Oeffnen(TestKanaele.B);
        _streams.Oeffnen(TestKanaele.D);
        var vorher = _staende[^1].ToDictionary(s => s.Kanal.Id, s => s.StelleId);

        _streams.Zusammenziehen(_streams.Tabs[2], _streams.Tabs[0]);

        var stand = _staende[^1];
        Assert.Equal(3, stand.Count);
        Assert.Equal(3, stand.Select(s => s.StelleId).Distinct().Count());
        // Umhängen in eine Kachel behält den Player und damit die Sitzung.
        Assert.All(stand, s => Assert.Equal(vorher[s.Kanal.Id], s.StelleId));
    }

    [Fact]
    public void Wiedergabezustand_kommt_je_Stream_an_stumm_zaehlt_mit()
    {
        _streams.Oeffnen(TestKanaele.A);
        _streams.Oeffnen(TestKanaele.B);
        _streams.Zusammenziehen(_streams.Tabs[1], _streams.Tabs[0]);
        var kacheln = _streams.Tabs[0].Streams;
        kacheln[1].IstStumm = true;

        _fabrik.Erzeugt.Single(w => w.Kanal == TestKanaele.A).Melden(WiedergabeZustand.Spielt);
        _fabrik.Erzeugt.Single(w => w.Kanal == TestKanaele.B).Melden(WiedergabeZustand.Puffert);

        var stand = _staende[^1].ToDictionary(s => s.Kanal.Id, s => s.Zustand);
        Assert.Equal(Abspielzustand.Spielt, stand[TestKanaele.A.Id]);
        Assert.Equal(Abspielzustand.Puffert, stand[TestKanaele.B.Id]);

        _fabrik.Erzeugt.Single(w => w.Kanal == TestKanaele.B).Melden(WiedergabeZustand.Spielt);
        Assert.All(_staende[^1], s => Assert.Equal(Abspielzustand.Spielt, s.Zustand));
    }

    [Fact]
    public void Live_Status_mit_Kategorie_geht_mit()
    {
        _streams.Oeffnen(TestKanaele.A);

        _liveStatus.Live(TestKanaele.A.Id, kategorie: "Just Chatting");

        Assert.Equal("Just Chatting", _staende[^1].Single().Live?.Kategorie);
    }

    [Fact]
    public void Geschlossener_Stream_fehlt_im_naechsten_Stand()
    {
        _streams.Oeffnen(TestKanaele.A);
        _streams.Oeffnen(TestKanaele.B);

        _streams.StreamSchliessen(_streams.Tabs[0].Streams[0]);

        Assert.Equal([TestKanaele.B.Id], _staende[^1].Select(s => s.Kanal.Id));
    }

    [Theory]
    [InlineData(WiedergabeZustand.Spielt, Abspielzustand.Spielt)]
    [InlineData(WiedergabeZustand.Puffert, Abspielzustand.Puffert)]
    [InlineData(WiedergabeZustand.Startet, Abspielzustand.Steht)]
    [InlineData(WiedergabeZustand.Offline, Abspielzustand.Steht)]
    [InlineData(WiedergabeZustand.Fehler, Abspielzustand.Steht)]
    [InlineData(WiedergabeZustand.Beendet, Abspielzustand.Steht)]
    public void Nur_Spielen_und_Puffern_koennen_zaehlen(WiedergabeZustand wiedergabe, Abspielzustand erwartet) =>
        Assert.Equal(erwartet, YamtrackKoordinator.Zustand(wiedergabe));

    [Fact]
    public void Status_des_Scrobblers_erscheint_in_der_Statusleiste()
    {
        Assert.Equal("Yamtrack: bereit", _koordinator.StatusText);
        Assert.True(_koordinator.IstSichtbar);

        _scrobbler.Status.Returns(new YamtrackStatus(YamtrackZustand.Fehler, "Yamtrack ist nicht erreichbar · 2 Berichte warten", 2));
        _scrobbler.StatusGeaendert += Raise.Event();

        Assert.True(_koordinator.HatFehler);
        Assert.Equal("Yamtrack ist nicht erreichbar · 2 Berichte warten", _koordinator.StatusText);
    }
}
