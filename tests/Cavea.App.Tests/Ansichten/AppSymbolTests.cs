using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cavea.App.Tests.Hilfen;

namespace Cavea.App.Tests.Ansichten;

/// <summary>
/// App-Symbol aus <c>tools/Erzeuge-Icon.py</c>: Liniensymbol für die Titelleisten (<c>AppSymbol.xaml</c>) und als Icon
/// (<c>Cavea.ico</c>), beide weiß auf transparentem Hintergrund ohne Kachel.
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

    [Fact]
    public void Das_Icon_ist_ein_weisses_Liniensymbol_auf_transparentem_Hintergrund()
    {
        var bilder = WpfTestThread.Ausfuehren(() =>
        {
            var ressource = Application.GetResourceStream(new Uri("/Cavea;component/Themen/Cavea.ico", UriKind.Relative));
            using var strom = ressource.Stream;
            var decoder = new IconBitmapDecoder(strom, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            return decoder.Frames.Select(f =>
            {
                var bgra = new FormatConvertedBitmap(f, PixelFormats.Bgra32, null, 0);
                var pixel = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
                bgra.CopyPixels(pixel, bgra.PixelWidth * 4, 0);
                return (Groesse: bgra.PixelWidth, Pixel: pixel);
            }).ToArray();
        });

        foreach (var (groesse, pixel) in bilder)
        {
            var durchsichtig = 0;
            for (var i = 0; i < pixel.Length; i += 4)
            {
                if (pixel[i + 3] == 0)
                {
                    durchsichtig++;
                }
                else if (pixel[i + 3] == 255)
                {
                    // Voll deckend sind nur die weißen Linien, keine dunkle Kachel.
                    Assert.True(pixel[i] == 255 && pixel[i + 1] == 255 && pixel[i + 2] == 255, $"Nur weiße Linien ({groesse} px).");
                }
            }

            // Die frühere Kachel deckte fast das ganze Bild; das Liniensymbol lässt mehr als ein Drittel frei.
            Assert.True(durchsichtig * 3 > groesse * groesse, $"Hintergrund transparent ({groesse} px).");
            Assert.Equal(0, pixel[3]);
        }
    }
}
