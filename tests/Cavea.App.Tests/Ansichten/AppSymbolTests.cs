using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cavea.App.Tests.Hilfen;

namespace Cavea.App.Tests.Ansichten;

/// <summary>
/// App-Symbol aus <c>tools/Erzeuge-Icon.py</c>: Liniensymbol für die Titelleisten (<c>AppSymbol.xaml</c>) und Kachel
/// als Icon (<c>Cavea.ico</c>).
/// </summary>
[Collection(WpfSammlung.Name)]
public sealed class AppSymbolTests
{
    [Fact]
    public void Das_Titelleisten_Symbol_ist_ein_quadratischer_eingefrorener_Vektor()
    {
        var (istVektor, eingefroren, breite, hoehe) = WpfTestThread.Ausfuehren(() =>
        {
            var bild = Application.Current.TryFindResource("Bild.AppSymbol") as DrawingImage;
            return (bild is not null, bild?.IsFrozen ?? false, bild?.Width ?? 0, bild?.Height ?? 0);
        });

        Assert.True(istVektor, "Bild.AppSymbol ist ein DrawingImage.");
        Assert.True(eingefroren, "Bild.AppSymbol ist eingefroren.");
        Assert.True(breite > 0);
        Assert.Equal(breite, hoehe, 3);
    }

    [Fact]
    public void Das_Icon_enthaelt_alle_Groessen()
    {
        var groessen = WpfTestThread.Ausfuehren(() =>
        {
            var ressource = Application.GetResourceStream(new Uri("/Cavea;component/Themen/Cavea.ico", UriKind.Relative));
            using var strom = ressource.Stream;
            var decoder = new IconBitmapDecoder(strom, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            return decoder.Frames.Select(f => f.PixelWidth).Order().ToArray();
        });

        Assert.Equal([16, 20, 24, 32, 40, 48, 64, 256], groessen);
    }
}
