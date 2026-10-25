using Cavea.App.Chat;

namespace Cavea.App.Tests.Chat;

public sealed class TabVervollstaendigerTests
{
    private static readonly Func<string, IReadOnlyList<string>> Emotes = wort =>
        new[] { "Kappa", "KappaPride", "KEKW" }.Where(e => e.StartsWith(wort, StringComparison.OrdinalIgnoreCase)).ToList();

    private readonly TabVervollstaendiger _vervollstaendiger = new();

    [Fact]
    public void Ergaenzt_das_Wort_vor_der_Einfuegemarke_mit_Leerzeichen()
    {
        var ergebnis = _vervollstaendiger.Weiter("hi ka", 5, false, Emotes);

        Assert.Equal(new Vervollstaendigung("hi Kappa ", 9), ergebnis);
    }

    [Fact]
    public void Weitere_Tabs_gehen_reihum_durch_die_Kandidaten()
    {
        var erstes = _vervollstaendiger.Weiter("k", 1, false, Emotes)!.Value;
        var zweites = _vervollstaendiger.Weiter(erstes.Text, erstes.Einfuegemarke, false, Emotes)!.Value;
        var drittes = _vervollstaendiger.Weiter(zweites.Text, zweites.Einfuegemarke, false, Emotes)!.Value;
        var viertes = _vervollstaendiger.Weiter(drittes.Text, drittes.Einfuegemarke, false, Emotes)!.Value;

        Assert.Equal(["Kappa ", "KappaPride ", "KEKW ", "Kappa "], new[] { erstes, zweites, drittes, viertes }.Select(v => v.Text));
    }

    [Fact]
    public void Umschalt_Tab_geht_rueckwaerts()
    {
        var ergebnis = _vervollstaendiger.Weiter("k", 1, true, Emotes)!.Value;

        Assert.Equal("KEKW ", ergebnis.Text);
    }

    [Fact]
    public void Mitten_im_Text_bleibt_der_Rest_erhalten()
    {
        var ergebnis = _vervollstaendiger.Weiter("ka genau", 2, false, Emotes)!.Value;

        Assert.Equal("Kappa genau", ergebnis.Text);
        Assert.Equal(6, ergebnis.Einfuegemarke);
    }

    [Fact]
    public void Eine_Aenderung_des_Texts_beginnt_einen_neuen_Durchlauf()
    {
        var erstes = _vervollstaendiger.Weiter("ka", 2, false, Emotes)!.Value;

        var neu = _vervollstaendiger.Weiter(erstes.Text + "ke", erstes.Einfuegemarke + 2, false, Emotes)!.Value;

        Assert.Equal("Kappa KEKW ", neu.Text);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("hallo ", 6)]
    [InlineData("@", 1)]
    [InlineData("xyz", 3)]
    public void Ohne_Wort_oder_Kandidaten_gibt_es_nichts(string text, int marke) =>
        Assert.Null(_vervollstaendiger.Weiter(text, marke, false, Emotes));
}
