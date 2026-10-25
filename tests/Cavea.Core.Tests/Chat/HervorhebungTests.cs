using Cavea.Core.Chat;
using Xunit;

namespace Cavea.Core.Tests.Chat;

public sealed class HervorhebungTests
{
    private static readonly Hervorhebung Muster = Hervorhebung.Erstellen(["tobi", "Kuchen", "c++", "  ", null, "TOBI"]);

    [Theory]
    [InlineData("hallo tobi")]
    [InlineData("TOBI!")]
    [InlineData("@Tobi, na?")]
    [InlineData("wer will kuchen")]
    [InlineData("ich mag c++ sehr")]
    [InlineData("(tobi)")]
    public void TrifftGanzeWoerterOhneGrossKleinschreibung(string text) => Assert.True(Muster.Trifft(text));

    [Theory]
    [InlineData("tobias")]
    [InlineData("hallo_tobi")]
    [InlineData("Kuchenblech")]
    [InlineData("tobi2")]
    [InlineData("")]
    public void TrifftKeineWortteile(string text) => Assert.False(Muster.Trifft(text));

    [Fact]
    public void UmlauteZaehlenAlsBuchstaben()
    {
        var muster = Hervorhebung.Erstellen(["bär"]);

        Assert.True(muster.Trifft("der Bär tanzt"));
        Assert.False(muster.Trifft("Bärchen"));
        Assert.False(muster.Trifft("Eisbär"));
    }

    [Fact]
    public void OhneWoerterTrifftNichts()
    {
        Assert.Same(Hervorhebung.Keine, Hervorhebung.Erstellen([null, " "]));
        Assert.False(Hervorhebung.Keine.Trifft("irgendwas"));
    }
}
