using System.Text.Json.Serialization;
using Cavea.Core.Ablage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Cavea.Core.Tests.Ablage;

public sealed class AtomareJsonDateiTests : IDisposable
{
    private readonly TestAblage _ablage = new();
    private readonly FakeTimeProvider _zeit = new(new DateTimeOffset(2026, 10, 25, 14, 30, 5, TimeSpan.Zero));
    private readonly string _pfad;

    public AtomareJsonDateiTests()
    {
        _zeit.SetLocalTimeZone(TimeZoneInfo.Utc);
        _pfad = Path.Combine(_ablage.Pfade.DatenOrdner, "wert.json");
    }

    public void Dispose() => _ablage.Dispose();

    [Fact]
    public async Task Fehlende_Datei_ergibt_null()
    {
        var wert = await Datei().LesenAsync(TestContext.Current.CancellationToken);

        Assert.Null(wert);
        Assert.Empty(_ablage.DatenDateien());
    }

    [Fact]
    public async Task Geschriebener_Wert_wird_wieder_gelesen_und_der_Ordner_angelegt()
    {
        var ct = TestContext.Current.CancellationToken;
        await Datei().SchreibenAsync(new TestWert("hallo", 42), ct);

        var wert = await Datei().LesenAsync(ct);

        Assert.Equal(new TestWert("hallo", 42), wert);
    }

    [Fact]
    public async Task Schreiben_ersetzt_den_alten_Stand_ohne_temporaere_Reste()
    {
        var ct = TestContext.Current.CancellationToken;
        var datei = Datei();
        await datei.SchreibenAsync(new TestWert("alt", 1), ct);

        await datei.SchreibenAsync(new TestWert("neu", 2), ct);

        Assert.Equal(new TestWert("neu", 2), await datei.LesenAsync(ct));
        Assert.Equal(["wert.json"], _ablage.DatenDateien());
    }

    [Theory]
    [InlineData("{ kaputt")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[1, 2]")]
    public async Task Beschaedigte_Datei_wird_gesichert_und_ergibt_null(string inhalt)
    {
        Directory.CreateDirectory(_ablage.Pfade.DatenOrdner);
        await File.WriteAllTextAsync(_pfad, inhalt, TestContext.Current.CancellationToken);

        var wert = await Datei().LesenAsync(TestContext.Current.CancellationToken);

        Assert.Null(wert);
        Assert.Equal(["wert.json.defekt-20261025-143005"], _ablage.DatenDateien());
        Assert.Equal(inhalt, await File.ReadAllTextAsync(Path.Combine(_ablage.Pfade.DatenOrdner, "wert.json.defekt-20261025-143005"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Mehrere_Sicherungen_in_derselben_Sekunde_ueberschreiben_sich_nicht()
    {
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(_ablage.Pfade.DatenOrdner);
        await File.WriteAllTextAsync(_pfad, "eins", ct);
        await Datei().LesenAsync(ct);
        await File.WriteAllTextAsync(_pfad, "zwei", ct);

        await Datei().LesenAsync(ct);

        Assert.Equal(["wert.json.defekt-20261025-143005", "wert.json.defekt-20261025-143005-2"], _ablage.DatenDateien());
    }

    [Fact]
    public async Task Gesperrte_Datei_wirft_und_bleibt_unangetastet()
    {
        var ct = TestContext.Current.CancellationToken;
        await Datei().SchreibenAsync(new TestWert("da", 1), ct);

        await using (new FileStream(_pfad, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => Datei().LesenAsync(ct));
        }

        Assert.Equal(new TestWert("da", 1), await Datei().LesenAsync(ct));
        Assert.Equal(["wert.json"], _ablage.DatenDateien());
    }

    [Fact]
    public async Task Gescheitertes_Schreiben_laesst_alten_Stand_und_keine_Reste()
    {
        var ct = TestContext.Current.CancellationToken;
        await Datei().SchreibenAsync(new TestWert("alt", 1), ct);

        await using (new FileStream(_pfad, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => Datei().SchreibenAsync(new TestWert("neu", 2), ct));
        }

        Assert.Equal(new TestWert("alt", 1), await Datei().LesenAsync(ct));
        Assert.Equal(["wert.json"], _ablage.DatenDateien());
    }

    [Fact]
    public async Task Abgebrochenes_Schreiben_hinterlaesst_keine_Reste()
    {
        using var abbruch = new CancellationTokenSource();
        await abbruch.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Datei().SchreibenAsync(new TestWert("x", 1), abbruch.Token));

        Assert.Empty(_ablage.DatenDateien());
    }

    private AtomareJsonDatei<TestWert> Datei() =>
        new(_pfad, TestJsonKontext.Default.TestWert, NullLogger.Instance, _zeit);
}

internal sealed record TestWert(string Text, int Zahl);

[JsonSerializable(typeof(TestWert))]
internal sealed partial class TestJsonKontext : JsonSerializerContext;
