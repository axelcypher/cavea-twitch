namespace Cavea.App.Bilder;

/// <summary>Was nach der Anzeige eines GIF-Einzelbilds mit seiner Fläche geschieht (Graphic Control Extension).</summary>
public enum GifEntsorgung
{
    /// <summary>Nicht festgelegt; wird wie <see cref="Belassen"/> behandelt.</summary>
    Keine = 0,

    /// <summary>Das Einzelbild bleibt stehen, das nächste wird darübergezeichnet.</summary>
    Belassen = 1,

    /// <summary>Die Fläche des Einzelbilds wird danach durchsichtig gelöscht.</summary>
    Hintergrund = 2,

    /// <summary>Die Leinwand wird danach auf den Stand vor diesem Einzelbild zurückgesetzt.</summary>
    Vorheriges = 3,
}

/// <summary>Lage, Entsorgung und Dauer eines GIF-Einzelbilds auf der logischen Leinwand.</summary>
public readonly record struct GifRahmen(int Links, int Oben, int Breite, int Hoehe, GifEntsorgung Entsorgung, TimeSpan Verzoegerung);

/// <summary>Ein Teilbild mit seinen Pixeln (BGRA, ein <see cref="uint"/> je Pixel, zeilenweise).</summary>
public sealed record GifTeilbild(GifRahmen Rahmen, uint[] Pixel);

/// <summary>
/// Setzt GIF-Teilbilder zu vollständigen Einzelbildern zusammen. GIF kennt nur volle oder keine Deckkraft:
/// durchsichtige Pixel des Teilbilds lassen die Leinwand stehen, alle anderen überschreiben sie.
/// </summary>
public static class GifKomposition
{
    /// <summary>Liefert je Teilbild die vollständige Leinwand nach dem Zeichnen (vor seiner Entsorgung).</summary>
    public static uint[][] Zusammensetzen(int breite, int hoehe, IReadOnlyList<GifTeilbild> teilbilder)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(breite);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hoehe);
        ArgumentNullException.ThrowIfNull(teilbilder);

        var leinwand = new uint[breite * hoehe];
        var ergebnis = new uint[teilbilder.Count][];
        for (var i = 0; i < teilbilder.Count; i++)
        {
            var (rahmen, pixel) = (teilbilder[i].Rahmen, teilbilder[i].Pixel);
            var gesichert = rahmen.Entsorgung == GifEntsorgung.Vorheriges ? (uint[])leinwand.Clone() : null;

            Zeichnen(leinwand, breite, hoehe, rahmen, pixel);
            ergebnis[i] = (uint[])leinwand.Clone();

            if (rahmen.Entsorgung == GifEntsorgung.Hintergrund)
                Leeren(leinwand, breite, hoehe, rahmen);
            else if (gesichert is not null)
                Array.Copy(gesichert, leinwand, leinwand.Length);
        }

        return ergebnis;
    }

    private static void Zeichnen(uint[] leinwand, int breite, int hoehe, GifRahmen rahmen, uint[] pixel)
    {
        var (x0, y0, x1, y1) = Beschneiden(breite, hoehe, rahmen);
        for (var y = y0; y < y1; y++)
        {
            var quelle = (y - rahmen.Oben) * rahmen.Breite;
            var ziel = y * breite;
            for (var x = x0; x < x1; x++)
            {
                var index = quelle + x - rahmen.Links;
                if (index >= pixel.Length)
                    break;

                var farbe = pixel[index];
                if ((farbe >> 24) != 0)
                    leinwand[ziel + x] = farbe | 0xFF000000;
            }
        }
    }

    private static void Leeren(uint[] leinwand, int breite, int hoehe, GifRahmen rahmen)
    {
        var (x0, y0, x1, y1) = Beschneiden(breite, hoehe, rahmen);
        for (var y = y0; y < y1; y++)
            Array.Clear(leinwand, y * breite + x0, Math.Max(0, x1 - x0));
    }

    private static (int X0, int Y0, int X1, int Y1) Beschneiden(int breite, int hoehe, GifRahmen r) =>
        (Math.Clamp(r.Links, 0, breite),
         Math.Clamp(r.Oben, 0, hoehe),
         Math.Clamp(r.Links + r.Breite, 0, breite),
         Math.Clamp(r.Oben + r.Hoehe, 0, hoehe));
}
