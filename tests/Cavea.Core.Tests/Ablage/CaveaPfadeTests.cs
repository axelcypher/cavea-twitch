using Cavea.Core.Ablage;
using Xunit;

namespace Cavea.Core.Tests.Ablage;

public sealed class CaveaPfadeTests
{
    [Fact]
    public void Standardorte_liegen_unter_AppData_und_LocalAppData()
    {
        var pfade = new CaveaPfade();

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var lokal = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.Equal(Path.Combine(appData, "Cavea"), pfade.DatenOrdner);
        Assert.Equal(Path.Combine(lokal, "Cavea"), pfade.LokalerOrdner);
    }

    [Fact]
    public void Abgeleitete_Pfade_folgen_der_Architektur()
    {
        var daten = Path.Combine(Path.GetTempPath(), "d");
        var lokal = Path.Combine(Path.GetTempPath(), "l");
        var pfade = new CaveaPfade(daten, lokal);

        Assert.Equal(Path.Combine(daten, "einstellungen.json"), pfade.EinstellungsDatei);
        Assert.Equal(Path.Combine(daten, "kanalliste.json"), pfade.KanallistenDatei);
        Assert.Equal(Path.Combine(daten, "zugang.bin"), pfade.ZugangsDatei);
        Assert.Equal(Path.Combine(lokal, "WebView2"), pfade.WebView2Ordner);
        Assert.Equal(Path.Combine(lokal, "logs"), pfade.LogOrdner);
        Assert.Equal(Path.Combine(lokal, "cache"), pfade.CacheOrdner);
    }

    [Fact]
    public void Relative_Basisordner_werden_absolut()
    {
        var pfade = new CaveaPfade("daten", "lokal");

        Assert.True(Path.IsPathFullyQualified(pfade.DatenOrdner));
        Assert.True(Path.IsPathFullyQualified(pfade.LokalerOrdner));
    }

    [Theory]
    [InlineData("", "lokal")]
    [InlineData("daten", " ")]
    public void Leere_Basisordner_sind_ungueltig(string daten, string lokal)
    {
        Assert.ThrowsAny<ArgumentException>(() => new CaveaPfade(daten, lokal));
    }
}
