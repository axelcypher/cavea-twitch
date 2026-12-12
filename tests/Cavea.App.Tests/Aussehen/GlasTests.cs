using Cavea.App.Gemeinsam;

namespace Cavea.App.Tests.Aussehen;

/// <summary>Wann Fenster Glas bekommen: Windows 11 ab 22H2, Einstellung an, Transparenzeffekte an, kein hoher Kontrast.</summary>
public sealed class GlasTests
{
    [Fact]
    public void Glas_unter_Windows_11_mit_Transparenzeffekten() =>
        Assert.True(Glas.Moeglich(new GlasLage(Gewuenscht: true, WindowsBuild: 22631, HoherKontrast: false, Transparenzeffekte: true)));

    [Fact]
    public void Ab_der_Mindestversion() =>
        Assert.True(Glas.Moeglich(new GlasLage(true, Glas.MindestBuild, false, true)));

    [Theory]
    [InlineData(false, 22631, false, true)]
    [InlineData(true, 22000, false, true)]
    [InlineData(true, 19045, false, true)]
    [InlineData(true, 22631, true, true)]
    [InlineData(true, 22631, false, false)]
    public void Sonst_deckend(bool gewuenscht, int build, bool hoherKontrast, bool transparenzeffekte) =>
        Assert.False(Glas.Moeglich(new GlasLage(gewuenscht, build, hoherKontrast, transparenzeffekte)));
}
