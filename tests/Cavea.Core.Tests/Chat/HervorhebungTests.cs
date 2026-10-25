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
    public void Trifft_ganze_Woerter_unabhaengig_von_der_Schreibung(string text) => Assert.True(Muster.Trifft(text));

    [Theory]
    [InlineData("tobias")]
    [InlineData("hallo_tobi")]
    [InlineData("Kuchenblech")]
    [InlineData("tobi2")]
    [InlineData("")]
    public void Trifft_keine_Wortteile(string text) => Assert.False(Muster.Trifft(text));

    [Fact]
    public void Umlaute_zaehlen_als_Buchstaben()
    {
        var muster = Hervorhebung.Erstellen(["bär"]);

        Assert.True(muster.Trifft("der Bär tanzt"));
        Assert.False(muster.Trifft("Bärchen"));
        Assert.False(muster.Trifft("Eisbär"));
    }

    [Fact]
    public void Ohne_Woerter_trifft_nichts()
    {
        Assert.Same(Hervorhebung.Keine, Hervorhebung.Erstellen([null, " "]));
        Assert.False(Hervorhebung.Keine.Trifft("irgendwas"));
    }
}
