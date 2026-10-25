using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Cavea.Core.Tests.Twitch.Hilfen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Kanaele;

public sealed class LiveStatusDienstTests : IAsyncDisposable
{
    private readonly FakeTimeProvider _zeit = new(TestWerte.Start);
    private readonly IHelixClient _helix = Substitute.For<IHelixClient>();
    private readonly IKanalliste _kanalliste = Substitute.For<IKanalliste>();
    private readonly ITwitchAnmeldung _anmeldung = TestWerte.Anmeldung();
    private readonly ListenLogger<LiveStatusDienst> _logger = new();
    private readonly LiveStatusDienst _dienst;
    private readonly Dictionary<string, LiveStatus> _twitch = new(StringComparer.Ordinal);
    private int _abfragen;
    private int _aenderungen;

    public LiveStatusDienstTests()
    {
        _kanalliste.Eintraege.Returns([new Kanal("1", "eins", "Eins"), new Kanal("2", "zwei", "Zwei")]);
        _helix.LiveStatusAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()).Returns(aufruf =>
        {
            Interlocked.Increment(ref _abfragen);
            lock (_twitch)
                return aufruf.Arg<IEnumerable<string>>().Select(id => _twitch.GetValueOrDefault(id) ?? LiveStatus.Offline(id)).ToList();
        });
        _dienst = new LiveStatusDienst(_helix, _kanalliste, _anmeldung, _zeit, _logger);
        _dienst.Geaendert += (_, _) => Interlocked.Increment(ref _aenderungen);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private int Abfragen => Volatile.Read(ref _abfragen);

    private int Aenderungen => Volatile.Read(ref _aenderungen);

    public async ValueTask DisposeAsync() => await _dienst.DisposeAsync();

    [Fact]
    public async Task StartenFragtSofortUndDannMinuetlichAb()
    {
        Live("1", 100);
        _dienst.Starten();

        await Warten.BisAsync(() => Aenderungen == 1);
        Assert.Equal(1, Abfragen);
        Assert.True(_dienst.Aktuell["1"].IstLive);
        Assert.False(_dienst.Aktuell["2"].IstLive);
        Assert.Equal(1, Aenderungen);

        _zeit.Advance(TimeSpan.FromSeconds(59));
        await Warten.KurzAsync();
        Assert.Equal(1, Abfragen);

        _zeit.Advance(TimeSpan.FromSeconds(1));
        await Warten.BisAsync(() => Abfragen == 2);
        _zeit.Advance(LiveStatusDienst.Intervall);
        await Warten.BisAsync(() => Abfragen == 3);
    }

    [Fact]
    public async Task GeaendertNurBeiEchtenAenderungen()
    {
        Live("1", 100);
        _dienst.Starten();
        await Warten.BisAsync(() => Aenderungen == 1);

        _zeit.Advance(LiveStatusDienst.Intervall);
        await Warten.BisAsync(() => Abfragen == 2);
        await Warten.KurzAsync();
        Assert.Equal(1, Aenderungen);

        Live("1", 150);
        _zeit.Advance(LiveStatusDienst.Intervall);
        await Warten.BisAsync(() => Aenderungen == 2);
        Assert.Equal(150, _dienst.Aktuell["1"].Zuschauer);

        Offline("1");
        _zeit.Advance(LiveStatusDienst.Intervall);
        await Warten.BisAsync(() => Aenderungen == 3);
        Assert.False(_dienst.Aktuell["1"].IstLive);
    }

    [Fact]
    public async Task BeobachteteKanaeleKommenDazu()
    {
        _dienst.Starten();
        await Warten.BisAsync(() => Abfragen == 1);

        _dienst.Beobachten(["9", "1", " "]);
        await Warten.BisAsync(() => _dienst.Aktuell.Count == 3);

        await _helix.Received(1).LiveStatusAsync(Arg.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { "1", "2", "9" })), Arg.Any<CancellationToken>());
        Assert.Equal(["1", "2", "9"], _dienst.Aktuell.Keys.Order());

        // Dieselbe Menge noch einmal löst nichts aus.
        _dienst.Beobachten(["1", "9"]);
        await Warten.KurzAsync();
        Assert.Equal(2, Abfragen);
    }

    [Fact]
    public async Task AenderungDerKanallisteFragtSofortAb()
    {
        _dienst.Starten();
        await Warten.BisAsync(() => Abfragen == 1);

        _kanalliste.Eintraege.Returns([new Kanal("3", "drei", "Drei")]);
        _kanalliste.Geaendert += Raise.Event();

        await Warten.BisAsync(() => _dienst.Aktuell.Keys.SequenceEqual(["3"]));
        Assert.Equal(2, Abfragen);
    }

    [Fact]
    public async Task OhneAnmeldungWirdNichtAbgefragtUndDerStandGeleert()
    {
        _dienst.Starten();
        await Warten.BisAsync(() => Aenderungen == 1);

        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _anmeldung.ZugangGeaendert += Raise.Event();

        await Warten.BisAsync(() => _dienst.Aktuell.Count == 0);
        Assert.Equal(2, Aenderungen);
        _zeit.Advance(LiveStatusDienst.Intervall * 3);
        await Warten.KurzAsync();
        Assert.Equal(1, Abfragen);

        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _anmeldung.ZugangGeaendert += Raise.Event();
        await Warten.BisAsync(() => Abfragen == 2);
    }

    [Fact]
    public async Task FehlerWerdenProtokolliertUndImNaechstenIntervallWiederholt()
    {
        Live("1", 5);
        _dienst.Starten();
        await Warten.BisAsync(() => Abfragen == 1);

        _helix.LiveStatusAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<LiveStatus>>(_ =>
            {
                Interlocked.Increment(ref _abfragen);
                throw new HelixFehler(503, "Twitch hat einen Serverfehler gemeldet.");
            });
        _zeit.Advance(LiveStatusDienst.Intervall);
        await Warten.BisAsync(() => Abfragen == 2);
        await Warten.BisAsync(() => _logger.Eintraege.Any(e => e.Stufe == LogLevel.Warning));
        Assert.True(_dienst.Aktuell["1"].IstLive);
        Assert.Equal(1, Aenderungen);

        _zeit.Advance(LiveStatusDienst.Intervall);
        await Warten.BisAsync(() => Abfragen == 3);
    }

    [Fact]
    public async Task AktualisierenFragtSofortAbAuchOhneStart()
    {
        Live("2", 1);

        await _dienst.AktualisierenAsync(Ct);

        Assert.True(_dienst.Aktuell["2"].IstLive);
        Assert.Equal(1, Aenderungen);
    }

    [Fact]
    public async Task AktualisierenGibtFehlerWeiter()
    {
        _helix.LiveStatusAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<LiveStatus>>(_ => throw new HelixFehler(0, "offline"));

        await Assert.ThrowsAsync<HelixFehler>(() => _dienst.AktualisierenAsync(Ct));
        Assert.Empty(_dienst.Aktuell);
    }

    [Fact]
    public async Task LeereListeBrauchtKeineAbfrage()
    {
        _kanalliste.Eintraege.Returns([]);

        await _dienst.AktualisierenAsync(Ct);

        Assert.Equal(0, Abfragen);
        Assert.Empty(_dienst.Aktuell);
        Assert.Equal(0, Aenderungen);
    }

    [Fact]
    public async Task NachDemVerwerfenRuhtAlles()
    {
        _dienst.Starten();
        await Warten.BisAsync(() => Abfragen == 1);

        await _dienst.DisposeAsync();
        _kanalliste.Geaendert += Raise.Event();
        _zeit.Advance(LiveStatusDienst.Intervall * 2);
        await Warten.KurzAsync();

        Assert.Equal(1, Abfragen);
        Assert.Throws<ObjectDisposedException>(_dienst.Starten);
    }

    private void Live(string id, int zuschauer)
    {
        lock (_twitch)
            _twitch[id] = new LiveStatus(id, true, "Titel", "Just Chatting", zuschauer, TestWerte.Start.AddHours(-1));
    }

    private void Offline(string id)
    {
        lock (_twitch)
            _twitch.Remove(id);
    }
}
