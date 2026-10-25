using System.Windows;
using Cavea.App.Gemeinsam;
using Cavea.App.Streams;
using Cavea.Core.Einstellungen;

namespace Cavea.App.Tests.Streams;

public sealed class MultiviewAnordnungTests
{
    private static readonly Size Flaeche = new(1600, 900);

    [Fact]
    public void Ein_Stream_fuellt_die_ganze_Flaeche()
    {
        var rechtecke = MultiviewAnordnung.Berechnen(MultiviewLayout.Fokus, 1, 0, Flaeche, 4, 40);

        Assert.Equal(new Rect(Flaeche), Assert.Single(rechtecke));
    }

    [Fact]
    public void Fokus_Layout_gibt_der_Fokus_Kachel_die_grosse_Flaeche_und_stapelt_die_anderen_rechts()
    {
        var rechtecke = MultiviewAnordnung.Berechnen(MultiviewLayout.Fokus, 3, 1, Flaeche, 4, 40);

        var gross = rechtecke[1];
        Assert.Equal(0, gross.X);
        Assert.Equal(Flaeche.Height, gross.Height);
        Assert.True(gross.Width > Flaeche.Width * 0.7);

        var (oben, unten) = (rechtecke[0], rechtecke[2]);
        Assert.Equal(gross.Right + 4, oben.X);
        Assert.Equal(oben.X, unten.X);
        Assert.Equal(0, oben.Y);
        Assert.Equal(oben.Bottom + 4, unten.Y);
        Assert.True(oben.Height <= (oben.Width / MultiviewAnordnung.Seitenverhaeltnis) + 40 + 0.001);
        Assert.False(oben.IntersectsWith(gross));
    }

    [Fact]
    public void Raster_mit_vier_Kacheln_ergibt_zwei_mal_zwei_gleich_grosse_Kacheln()
    {
        var rechtecke = MultiviewAnordnung.Berechnen(MultiviewLayout.Raster, 4, 0, Flaeche, 4, 40);

        Assert.Equal(4, rechtecke.Count);
        Assert.Single(rechtecke.Select(r => (r.Width, r.Height)).Distinct());
        Assert.Equal(2, rechtecke.Select(r => r.X).Distinct().Count());
        Assert.Equal(2, rechtecke.Select(r => r.Y).Distinct().Count());
    }

    [Fact]
    public void Raster_zentriert_eine_unvollstaendige_letzte_Zeile()
    {
        var rechtecke = MultiviewAnordnung.Berechnen(MultiviewLayout.Raster, 3, 0, Flaeche, 0, 0);

        var letzte = rechtecke[2];
        Assert.Equal(Flaeche.Width / 2, letzte.X + (letzte.Width / 2), 3);
    }

    [Fact]
    public void Raster_waehlt_die_Aufteilung_mit_dem_groessten_Bild()
    {
        // Sehr breite Fläche: zwei Kacheln nebeneinander statt untereinander.
        var (spalten, zeilen) = MultiviewAnordnung.BesteAufteilung(2, new Size(1600, 450), 0, 0);

        Assert.Equal((2, 1), (spalten, zeilen));
    }

    [Theory]
    [InlineData(0, 2, AblageZone.Davor, 1)]
    [InlineData(0, 2, AblageZone.Dahinter, 2)]
    [InlineData(2, 0, AblageZone.Davor, 0)]
    [InlineData(2, 0, AblageZone.Dahinter, 1)]
    public void Zielindex_beim_Umsortieren_beruecksichtigt_die_Herkunft(int quelle, int ziel, AblageZone zone, int erwartet) =>
        Assert.Equal(erwartet, ZiehenVerhalten.ZielIndex(quelle, ziel, zone));

    [Theory]
    [InlineData(10, AblageZone.Davor)]
    [InlineData(50, AblageZone.Darauf)]
    [InlineData(90, AblageZone.Dahinter)]
    public void Zone_ergibt_sich_aus_der_Mausposition(double position, AblageZone erwartet) =>
        Assert.Equal(erwartet, ZiehenVerhalten.ZoneBestimmen(position, 100, zusammenziehenErlaubt: true));
}
