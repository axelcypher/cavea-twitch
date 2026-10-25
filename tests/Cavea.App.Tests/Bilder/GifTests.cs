using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cavea.App.Bilder;
using Cavea.App.Tests.Hilfen;

namespace Cavea.App.Tests.Bilder;

public sealed class GifZeitplanTests
{
    private static readonly GifZeitplan Zeitplan = new([Ms(100), Ms(50), Ms(200)]);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(99, 0)]
    [InlineData(100, 1)]
    [InlineData(149, 1)]
    [InlineData(150, 2)]
    [InlineData(349, 2)]
    [InlineData(350, 0)]
    [InlineData(1_000_050, 1)]
    public void Frame_ergibt_sich_aus_der_Zeit_in_der_Endlosschleife(int millisekunden, int erwartet) =>
        Assert.Equal(erwartet, Zeitplan.FrameBei(Ms(millisekunden)));

    [Fact]
    public void Gesamtdauer_ist_die_Summe_der_Verzoegerungen() =>
        Assert.Equal(Ms(350), Zeitplan.Gesamtdauer);

    [Theory]
    [InlineData(0, 100)]
    [InlineData(1, 100)]
    [InlineData(2, 20)]
    [InlineData(10, 100)]
    [InlineData(7, 70)]
    public void Verzoegerungen_bis_10_ms_werden_wie_im_Browser_zu_100_ms(int hundertstel, int erwarteteMs) =>
        Assert.Equal(Ms(erwarteteMs), GifZeitplan.Normalisieren(hundertstel));

    [Fact]
    public void Leerer_Zeitplan_ist_ungueltig() =>
        Assert.Throws<ArgumentException>(() => new GifZeitplan([]));

    private static TimeSpan Ms(int wert) => TimeSpan.FromMilliseconds(wert);
}

public sealed class GifKompositionTests
{
    private const uint Rot = 0xFFFF0000;
    private const uint Blau = 0xFF0000FF;
    private const uint Gruen = 0xFF00FF00;
    private const uint Leer = 0;

    [Fact]
    public void Belassen_zeichnet_Teilbilder_uebereinander()
    {
        var ergebnis = GifKomposition.Zusammensetzen(2, 2,
        [
            Teilbild(0, 0, 2, 2, GifEntsorgung.Belassen, Rot, Rot, Rot, Rot),
            Teilbild(1, 1, 1, 1, GifEntsorgung.Belassen, Blau),
        ]);

        Assert.Equal([Rot, Rot, Rot, Rot], ergebnis[0]);
        Assert.Equal([Rot, Rot, Rot, Blau], ergebnis[1]);
    }

    [Fact]
    public void Durchsichtige_Pixel_lassen_die_Leinwand_stehen()
    {
        var ergebnis = GifKomposition.Zusammensetzen(2, 1,
        [
            Teilbild(0, 0, 2, 1, GifEntsorgung.Keine, Rot, Rot),
            Teilbild(0, 0, 2, 1, GifEntsorgung.Keine, Leer, Blau),
        ]);

        Assert.Equal([Rot, Blau], ergebnis[1]);
    }

    [Fact]
    public void Hintergrund_leert_die_Flaeche_des_Teilbilds_nach_der_Anzeige()
    {
        var ergebnis = GifKomposition.Zusammensetzen(2, 1,
        [
            Teilbild(0, 0, 2, 1, GifEntsorgung.Belassen, Rot, Rot),
            Teilbild(1, 0, 1, 1, GifEntsorgung.Hintergrund, Blau),
            Teilbild(0, 0, 1, 1, GifEntsorgung.Belassen, Gruen),
        ]);

        Assert.Equal([Rot, Blau], ergebnis[1]);
        Assert.Equal([Gruen, Leer], ergebnis[2]);
    }

    [Fact]
    public void Vorheriges_stellt_die_Leinwand_vor_dem_Teilbild_wieder_her()
    {
        var ergebnis = GifKomposition.Zusammensetzen(2, 1,
        [
            Teilbild(0, 0, 2, 1, GifEntsorgung.Belassen, Rot, Rot),
            Teilbild(0, 0, 2, 1, GifEntsorgung.Vorheriges, Blau, Blau),
            Teilbild(1, 0, 1, 1, GifEntsorgung.Belassen, Gruen),
        ]);

        Assert.Equal([Blau, Blau], ergebnis[1]);
        Assert.Equal([Rot, Gruen], ergebnis[2]);
    }

    [Fact]
    public void Teilbilder_ausserhalb_der_Leinwand_werden_beschnitten()
    {
        var ergebnis = GifKomposition.Zusammensetzen(2, 1, [Teilbild(1, 0, 2, 1, GifEntsorgung.Belassen, Rot, Blau)]);

        Assert.Equal([Leer, Rot], ergebnis[0]);
    }

    private static GifTeilbild Teilbild(int links, int oben, int breite, int hoehe, GifEntsorgung entsorgung, params uint[] pixel) =>
        new(new GifRahmen(links, oben, breite, hoehe, entsorgung, TimeSpan.FromMilliseconds(100)), pixel);
}

[Collection(WpfSammlung.Name)]
public sealed class BildDekodiererTests
{
    private static readonly (byte, byte, byte)[] Palette = [(255, 0, 0), (0, 0, 255), (0, 255, 0), (0, 0, 0)];

    [Theory]
    [InlineData(112, 112, 100, true)]
    [InlineData(120, 120, 1000, false)]
    [InlineData(4000, 4000, 2, false)]
    [InlineData(0, 10, 1, false)]
    [InlineData(10, 10, 0, false)]
    public void Groesse_wird_vor_dem_Lesen_der_Pixel_gegen_das_Budget_geprueft(int breite, int hoehe, int einzelbilder, bool passt) =>
        Assert.Equal(passt, BildDekodierer.PasstInsBudget(breite, hoehe, einzelbilder));
    [Fact]
    public void Animiertes_GIF_liefert_zusammengesetzte_Einzelbilder_und_Verzoegerungen()
    {
        var gif = new GifBauer(2, 2, Palette)
            .Bild(0, 0, 2, 2, [0, 0, 0, 0], hundertstel: 10, entsorgung: 1)
            .Bild(1, 1, 1, 1, [1], hundertstel: 20, entsorgung: 1)
            .Bauen();

        var (daten, pixel) = WpfTestThread.Ausfuehren(() =>
        {
            var d = BildDekodierer.Dekodieren(gif);
            return (d, d.Einzelbilder.Select(b => Pixel((BitmapSource)b)).ToList());
        });

        Assert.True(daten.IstAnimiert);
        Assert.Equal((2, 2), (daten.PixelBreite, daten.PixelHoehe));
        Assert.Equal([TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200)], daten.Zeitplan!.Verzoegerungen);
        Assert.Equal([0xFFFF0000u, 0xFFFF0000u, 0xFFFF0000u, 0xFFFF0000u], pixel[0]);
        Assert.Equal([0xFFFF0000u, 0xFFFF0000u, 0xFFFF0000u, 0xFF0000FFu], pixel[1]);
        Assert.All(daten.Einzelbilder, b => Assert.True(b.IsFrozen));
    }

    [Fact]
    public void Entsorgung_Hintergrund_aus_echtem_GIF_wird_beachtet()
    {
        var gif = new GifBauer(2, 1, Palette)
            .Bild(0, 0, 2, 1, [0, 0], hundertstel: 5, entsorgung: 2)
            .Bild(0, 0, 1, 1, [1], hundertstel: 5, entsorgung: 1)
            .Bauen();

        var zweites = WpfTestThread.Ausfuehren(() => Pixel((BitmapSource)BildDekodierer.Dekodieren(gif).Einzelbilder[1]));

        Assert.Equal([0xFF0000FFu, 0u], zweites);
    }

    [Fact]
    public void Transparenter_Index_laesst_das_vorige_Bild_durchscheinen()
    {
        var gif = new GifBauer(2, 1, Palette)
            .Bild(0, 0, 2, 1, [0, 0], hundertstel: 5, entsorgung: 1)
            .Bild(0, 0, 2, 1, [3, 2], hundertstel: 5, entsorgung: 1, transparent: 3)
            .Bauen();

        var zweites = WpfTestThread.Ausfuehren(() => Pixel((BitmapSource)BildDekodierer.Dekodieren(gif).Einzelbilder[1]));

        Assert.Equal([0xFFFF0000u, 0xFF00FF00u], zweites);
    }

    [Fact]
    public void GIF_mit_einem_Einzelbild_ist_statisch()
    {
        var gif = new GifBauer(1, 1, Palette).Bild(0, 0, 1, 1, [2], hundertstel: 10, entsorgung: 0).Bauen();

        var daten = WpfTestThread.Ausfuehren(() => BildDekodierer.Dekodieren(gif));

        Assert.False(daten.IstAnimiert);
        Assert.Null(daten.Zeitplan);
    }

    [Fact]
    public void PNG_wird_als_statisches_eingefrorenes_Bild_dekodiert()
    {
        var daten = WpfTestThread.Ausfuehren(() => BildDekodierer.Dekodieren(Png(3, 2)));

        Assert.False(daten.IstAnimiert);
        Assert.Equal((3, 2), (daten.PixelBreite, daten.PixelHoehe));
        Assert.True(daten.Einzelbilder[0].IsFrozen);
    }

    [Fact]
    public void Kaputte_Daten_werfen() =>
        Assert.ThrowsAny<Exception>(() => WpfTestThread.Ausfuehren(() => BildDekodierer.Dekodieren([1, 2, 3, 4])));

    internal static byte[] Png(int breite, int hoehe) => WpfTestThread.Ausfuehren(() =>
    {
        var pixel = Enumerable.Repeat(0xFF336699u, breite * hoehe).ToArray();
        var bild = BitmapSource.Create(breite, hoehe, 96, 96, PixelFormats.Bgra32, null, pixel, breite * 4);
        var kodierer = new PngBitmapEncoder();
        kodierer.Frames.Add(BitmapFrame.Create(bild));
        using var strom = new MemoryStream();
        kodierer.Save(strom);
        return strom.ToArray();
    });

    private static uint[] Pixel(BitmapSource bild)
    {
        var pixel = new uint[bild.PixelWidth * bild.PixelHeight];
        bild.CopyPixels(pixel, bild.PixelWidth * 4, 0);
        return pixel;
    }
}
