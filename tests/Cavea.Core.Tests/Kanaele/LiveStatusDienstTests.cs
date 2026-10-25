using Cavea.Core.Kanaele;
using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Kanaele;

/// <remarks>
/// Taktgeber der Tests ist <see cref="LiveStatusDienst.Leerlauf"/>: Jeder Anlass, der die wartende Schleife weckt, endet
/// mit genau einem weiteren Leerlauf-Eintrag, sobald er abgefragt ist.
/// </remarks>
public sealed class LiveStatusDienstTests : IAsyncDisposable
{
    private static readonly string[] MitBeobachteten = ["1", "2", "9"];

    private readonly TestUhr _zeit = new();
    private readonly IHelixClient _helix = Substitute.For<IHelixClient>();
    private readonly IKanalliste _kanalliste = Substitute.For<IKanalliste>();
    private readonly ITwitchAnmeldung _anmeldung = TestWerte.Anmeldung();
    private readonly ListenLogger<LiveStatusDienst> _logger = new();
    private readonly LiveStatusDienst _dienst;
    private readonly Dictionary<string, LiveStatus> _twitch = new(StringComparer.Ordinal);
    private int _abfragen;
    private int _aenderungen;
    private int _leerlauf;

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
    public async Task Starten_fragt_sofort_und_dann_minuetlich_ab()
    {
        Live("1", 100);

        await GestartetAsync();

        Assert.Equal(1, Abfragen);
        Assert.True(_dienst.Aktuell["1"].IstLive);
        Assert.False(_dienst.Aktuell["2"].IstLive);
        Assert.Equal(1, Aenderungen);

        // Nach 59 Sekunden ist der Takt noch nicht fällig.
        _zeit.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal([TimeSpan.FromSeconds(1)], _zeit.Restzeiten);
        Assert.Equal(1, Abfragen);

        await TaktAsync();
        Assert.Equal(2, Abfragen);
        await TaktAsync();
        Assert.Equal(3, Abfragen);
    }

    [Fact]
    public async Task Geaendert_nur_bei_echten_Aenderungen()
    {
        Live("1", 100);
        await GestartetAsync();

        await TaktAsync();
        Assert.Equal(2, Abfragen);
        Assert.Equal(1, Aenderungen);

        Live("1", 150);
        await TaktAsync();
        Assert.Equal(2, Aenderungen);
        Assert.Equal(150, _dienst.Aktuell["1"].Zuschauer);

        Offline("1");
        await TaktAsync();
        Assert.Equal(3, Aenderungen);
        Assert.False(_dienst.Aktuell["1"].IstLive);
    }

    [Fact]
    public async Task Beobachtete_Kanaele_kommen_dazu()
    {
        await GestartetAsync();

        _dienst.Beobachten(["9", "1", " "]);
        await VerarbeitetAsync();

        await _helix.Received(1).LiveStatusAsync(Arg.Is<IEnumerable<string>>(ids => ids.SequenceEqual(MitBeobachteten)), Arg.Any<CancellationToken>());
        Assert.Equal(MitBeobachteten, _dienst.Aktuell.Keys.Order());

        // Dieselbe Menge noch einmal weckt die Schleife gar nicht erst.
        _dienst.Beobachten(["1", "9"]);
        Assert.Equal(2, Abfragen);
        Assert.Equal(_leerlauf, _logger.Anzahl(LiveStatusDienst.Leerlauf));
    }

    [Fact]
    public async Task Aenderung_der_Kanalliste_fragt_sofort_ab()
    {
        await GestartetAsync();

        _kanalliste.Eintraege.Returns([new Kanal("3", "drei", "Drei")]);
        _kanalliste.Geaendert += Raise.Event();
        await VerarbeitetAsync();

        Assert.Equal(["3"], _dienst.Aktuell.Keys);
        Assert.Equal(2, Abfragen);
    }

    [Fact]
    public async Task Ohne_Anmeldung_wird_nicht_abgefragt_und_der_Stand_geleert()
    {
        await GestartetAsync();

        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _anmeldung.ZugangGeaendert += Raise.Event();
        await VerarbeitetAsync();

        Assert.Empty(_dienst.Aktuell);
        Assert.Equal(2, Aenderungen);
        await TaktAsync();
        await TaktAsync();
        Assert.Equal(1, Abfragen);

        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _anmeldung.ZugangGeaendert += Raise.Event();
        await VerarbeitetAsync();
        Assert.Equal(2, Abfragen);
    }

    [Fact]
    public async Task Fehler_werden_protokolliert_und_im_naechsten_Takt_wiederholt()
    {
        Live("1", 5);
        await GestartetAsync();

        _helix.LiveStatusAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<LiveStatus>>(_ =>
            {
                Interlocked.Increment(ref _abfragen);
                throw new HelixFehler(503, "Twitch hat einen Serverfehler gemeldet.");
            });
        await TaktAsync();

        Assert.Equal(2, Abfragen);
        Assert.Contains(_logger.Eintraege, e => e.Stufe == LogLevel.Warning && e.Ausnahme is HelixFehler);
        Assert.True(_dienst.Aktuell["1"].IstLive);
        Assert.Equal(1, Aenderungen);

        await TaktAsync();
        Assert.Equal(3, Abfragen);
    }

    [Fact]
    public async Task Aktualisieren_fragt_sofort_ab_auch_ohne_Start()
    {
        Live("2", 1);

        await _dienst.AktualisierenAsync(Ct);

        Assert.True(_dienst.Aktuell["2"].IstLive);
        Assert.Equal(1, Aenderungen);
    }

    [Fact]
    public async Task Aktualisieren_gibt_Fehler_weiter()
    {
        _helix.LiveStatusAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<LiveStatus>>(_ => throw new HelixFehler(0, "offline"));

        await Assert.ThrowsAsync<HelixFehler>(() => _dienst.AktualisierenAsync(Ct));
        Assert.Empty(_dienst.Aktuell);
    }

    [Fact]
    public async Task Leere_Liste_braucht_keine_Abfrage()
    {
        _kanalliste.Eintraege.Returns([]);

        await _dienst.AktualisierenAsync(Ct);

        Assert.Equal(0, Abfragen);
        Assert.Empty(_dienst.Aktuell);
        Assert.Equal(0, Aenderungen);
    }

    [Fact]
    public async Task Nach_dem_Verwerfen_ruht_alles()
    {
        await GestartetAsync();

        await _dienst.DisposeAsync();
        _kanalliste.Geaendert += Raise.Event();

        Assert.Empty(_zeit.Restzeiten);
        Assert.Equal(1, Abfragen);
        Assert.Throws<ObjectDisposedException>(_dienst.Starten);
    }

    /// <summary>Startet und wartet, bis die erste Abfrage durch ist.</summary>
    private Task GestartetAsync()
    {
        _dienst.Starten();
        return VerarbeitetAsync();
    }

    /// <summary>Wartet, bis die Schleife den letzten Anlass abgefragt hat und wieder wartet.</summary>
    private Task VerarbeitetAsync() => _logger.EreignisAsync(LiveStatusDienst.Leerlauf, ++_leerlauf);

    /// <summary>Stellt die Uhr auf den nächsten Takt und wartet, bis dessen Abfrage durch ist.</summary>
    private async Task TaktAsync()
    {
        await _zeit.VorstellenZuTimerAsync(rest => rest > TimeSpan.Zero && rest <= LiveStatusDienst.Intervall, "Takt gestellt");
        await VerarbeitetAsync();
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
