using System.Windows.Media;
using Cavea.App.Chat;
using Cavea.App.Themen;

namespace Cavea.App.Tests.Chat;

public sealed class NamensFarbeTests
{
    [Theory]
    [InlineData("#0000FF")]
    [InlineData("#000000")]
    [InlineData("#1A0A2E")]
    [InlineData("#8B0000")]
    public void Dunkle_Farben_werden_bis_zum_Mindestkontrast_aufgehellt(string hex)
    {
        var farbe = NamensFarbe.Fuer(hex, "nutzer");

        Assert.True(NamensFarbe.KleinsterKontrast(farbe, NamensFarbe.Hintergruende) >= NamensFarbe.MindestKontrast);
    }

    [Theory]
    [InlineData("#8A2BE2")]
    [InlineData("#B22222")]
    [InlineData("#2E8B57")]
    public void Namen_sind_auch_auf_hervorgehobenen_Zeilen_lesbar(string hex)
    {
        var farbe = NamensFarbe.Fuer(hex, "nutzer");

        foreach (var hintergrund in new[] { Farbpalette.ChatHervorhebung, Farbpalette.ChatPunkte, Farbpalette.ChatHinweis, Farbpalette.Schwebe })
            Assert.True(NamensFarbe.Kontrast(farbe, hintergrund) >= NamensFarbe.MindestKontrast, $"{hex} auf {hintergrund}");
    }

    [Fact]
    public void Aufhellen_behaelt_den_Farbton()
    {
        var farbe = NamensFarbe.Fuer("#0000FF", "nutzer");

        Assert.True(farbe.B > farbe.R && farbe.B > farbe.G);
    }

    [Theory]
    [InlineData("#FFFFFF")]
    [InlineData("#FF7F50")]
    [InlineData("#9ACD32")]
    public void Helle_Farben_bleiben_unveraendert(string hex)
    {
        Assert.True(NamensFarbe.Parsen(hex, out var original));

        Assert.Equal(original, NamensFarbe.Fuer(hex, "nutzer"));
    }

    [Fact]
    public void Ohne_Farbe_gibt_es_eine_stabile_lesbare_Palettenfarbe()
    {
        var erste = NamensFarbe.Fuer(null, "chatter42");
        var zweite = NamensFarbe.Fuer(null, "CHATTER42");

        Assert.Equal(erste, zweite);
        Assert.True(NamensFarbe.KleinsterKontrast(erste, NamensFarbe.Hintergruende) >= NamensFarbe.MindestKontrast);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("blau")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    public void Ungueltige_Farben_fallen_auf_die_Palette_zurueck(string? hex) =>
        Assert.Equal(NamensFarbe.Fuer(null, "x"), NamensFarbe.Fuer(hex, "x"));

    [Fact]
    public void Kontrast_von_Schwarz_und_Weiss_ist_21() =>
        Assert.Equal(21, NamensFarbe.Kontrast(Colors.Black, Colors.White), 3);
}
