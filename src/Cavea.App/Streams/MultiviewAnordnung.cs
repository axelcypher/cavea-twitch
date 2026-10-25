using System.Windows;
using Cavea.Core.Einstellungen;

namespace Cavea.App.Streams;

/// <summary>Berechnet die Kachelflächen im Multiview (Fokus- und Raster-Layout); reine Geometrie.</summary>
public static class MultiviewAnordnung
{
    /// <summary>Anteil der Breite, den die kleinen Kacheln im Fokus-Layout bekommen.</summary>
    public const double SeitenAnteil = 0.25;

    /// <summary>Mindestbreite der Spalte mit kleinen Kacheln, sofern Platz ist.</summary>
    public const double MindestSeitenbreite = 180;

    /// <summary>Seitenverhältnis des Bilds.</summary>
    public const double Seitenverhaeltnis = 16d / 9d;

    /// <param name="layout">Fokus- oder Raster-Layout.</param>
    /// <param name="anzahl">Zahl der Kacheln.</param>
    /// <param name="fokusIndex">Index der großen Kachel im Fokus-Layout.</param>
    /// <param name="flaeche">Verfügbare Fläche.</param>
    /// <param name="abstand">Abstand zwischen Kacheln.</param>
    /// <param name="leistenHoehe">Höhe der Bedienleiste unter jedem Bild (zählt nicht zum 16:9-Bild).</param>
    /// <returns>Eine Fläche je Kachel in Eingangsreihenfolge.</returns>
    public static IReadOnlyList<Rect> Berechnen(MultiviewLayout layout, int anzahl, int fokusIndex, Size flaeche, double abstand, double leistenHoehe)
    {
        if (anzahl <= 0 || flaeche.Width <= 0 || flaeche.Height <= 0)
            return [];
        if (anzahl == 1)
            return [new Rect(flaeche)];

        return layout == MultiviewLayout.Raster
            ? Raster(anzahl, flaeche, abstand, leistenHoehe)
            : Fokus(anzahl, Math.Clamp(fokusIndex, 0, anzahl - 1), flaeche, abstand, leistenHoehe);
    }

    private static Rect[] Fokus(int anzahl, int fokusIndex, Size flaeche, double abstand, double leistenHoehe)
    {
        var seite = Math.Max(flaeche.Width * SeitenAnteil, Math.Min(MindestSeitenbreite, flaeche.Width / 3));
        var hauptBreite = Math.Max(0, flaeche.Width - seite - abstand);
        var klein = anzahl - 1;
        var kachelHoehe = Math.Max(0, (flaeche.Height - (abstand * (klein - 1))) / klein);

        // Kleine Kacheln nicht höher als ihr 16:9-Bild samt Leiste; überzählige Höhe bleibt unten frei.
        kachelHoehe = Math.Min(kachelHoehe, (seite / Seitenverhaeltnis) + leistenHoehe);

        var ergebnis = new Rect[anzahl];
        var position = 0;
        for (var i = 0; i < anzahl; i++)
        {
            if (i == fokusIndex)
            {
                ergebnis[i] = new Rect(0, 0, hauptBreite, flaeche.Height);
                continue;
            }

            ergebnis[i] = new Rect(hauptBreite + abstand, position * (kachelHoehe + abstand), seite, kachelHoehe);
            position++;
        }

        return ergebnis;
    }

    private static Rect[] Raster(int anzahl, Size flaeche, double abstand, double leistenHoehe)
    {
        var (spalten, zeilen) = BesteAufteilung(anzahl, flaeche, abstand, leistenHoehe);
        var breite = Math.Max(0, (flaeche.Width - (abstand * (spalten - 1))) / spalten);
        var hoehe = Math.Max(0, (flaeche.Height - (abstand * (zeilen - 1))) / zeilen);

        var ergebnis = new Rect[anzahl];
        for (var i = 0; i < anzahl; i++)
        {
            var zeile = i / spalten;
            var spalte = i % spalten;

            // Eine unvollständige letzte Zeile wird mittig ausgerichtet.
            var inZeile = Math.Min(spalten, anzahl - (zeile * spalten));
            var versatz = (spalten - inZeile) * (breite + abstand) / 2;
            ergebnis[i] = new Rect(versatz + (spalte * (breite + abstand)), zeile * (hoehe + abstand), breite, hoehe);
        }

        return ergebnis;
    }

    /// <summary>Spalten- und Zeilenzahl, bei der das 16:9-Bild jeder Kachel am größten wird.</summary>
    internal static (int Spalten, int Zeilen) BesteAufteilung(int anzahl, Size flaeche, double abstand, double leistenHoehe)
    {
        var beste = (Spalten: 1, Zeilen: anzahl);
        var besteFlaeche = -1d;
        for (var spalten = 1; spalten <= anzahl; spalten++)
        {
            var zeilen = (int)Math.Ceiling(anzahl / (double)spalten);
            var breite = (flaeche.Width - (abstand * (spalten - 1))) / spalten;
            var bildHoehe = ((flaeche.Height - (abstand * (zeilen - 1))) / zeilen) - leistenHoehe;
            if (breite <= 0 || bildHoehe <= 0)
                continue;

            var bildBreite = Math.Min(breite, bildHoehe * Seitenverhaeltnis);
            var bildFlaeche = bildBreite * (bildBreite / Seitenverhaeltnis);
            if (bildFlaeche > besteFlaeche + 0.5)
            {
                besteFlaeche = bildFlaeche;
                beste = (spalten, zeilen);
            }
        }

        return beste;
    }
}
