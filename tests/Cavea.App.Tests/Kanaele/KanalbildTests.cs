using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cavea.App.Bilder;
using Cavea.App.Kanaele;
using Cavea.App.Tests.Hilfen;

namespace Cavea.App.Tests.Kanaele;

public sealed class KanalbildTests
{
    [Fact]
    public void Quadratische_Bilder_fuellen_den_Kreis_genau()
    {
        Assert.Equal(new Rect(0, 0, 32, 32), Kanalbild.Fuellen(new Size(32, 32), 300, 300));
    }

    [Fact]
    public void Breite_und_hohe_Bilder_werden_mittig_beschnitten_statt_verzerrt()
    {
        Assert.Equal(new Rect(-16, 0, 64, 32), Kanalbild.Fuellen(new Size(32, 32), 600, 300));
        Assert.Equal(new Rect(0, -14, 28, 56), Kanalbild.Fuellen(new Size(28, 28), 150, 300));
    }

    [Fact]
    public void Ohne_Bildmasse_fuellt_das_Bild_die_Flaeche()
    {
        Assert.Equal(new Rect(0, 0, 32, 32), Kanalbild.Fuellen(new Size(32, 32), 0, 0));
    }

    [Fact]
    public void Zeigt_den_Anfangsbuchstaben_bis_das_Bild_geladen_ist_und_bei_Fehlern() => WpfTestThread.Ausfuehren(() =>
    {
        var eintrag = new BildEintrag(new Uri("https://bild.test/alpha.png"), null, null);
        var element = new Kanalbild { Eintrag = eintrag, Kuerzel = "A", Width = 32, Height = 32 };
        element.Measure(new Size(100, 100));
        element.Arrange(new Rect(0, 0, 32, 32));
        Assert.False(element.ZeigtBild);

        var pixel = new uint[64 * 64];
        var bild = BitmapSource.Create(64, 64, 96, 96, PixelFormats.Pbgra32, null, pixel, 64 * 4);
        bild.Freeze();
        eintrag.Setzen(new BildDaten([bild], null, 64, 64, pixel.Length * 4L));
        Assert.True(element.ZeigtBild);

        var kaputt = new BildEintrag(new Uri("https://bild.test/kaputt.png"), null, null);
        kaputt.Setzen(null);
        element.Eintrag = kaputt;
        Assert.False(element.ZeigtBild);
        Assert.Equal(new Size(32, 32), element.RenderSize);
    });
}
