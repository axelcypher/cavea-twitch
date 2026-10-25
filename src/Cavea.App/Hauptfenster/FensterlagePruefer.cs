using System.Windows;
using Cavea.Core.Einstellungen;

namespace Cavea.App.Hauptfenster;

/// <summary>Prüft eine gespeicherte Fensterlage gegen die aktuellen Bildschirme.</summary>
public static class FensterlagePruefer
{
    /// <summary>So viel vom Fenster muss sichtbar sein, damit man es noch greifen kann.</summary>
    public const double MindestSichtbar = 100;

    /// <summary>Mindestbreite des Hauptfensters.</summary>
    public const double MindestBreite = 800;

    /// <summary>Mindesthöhe des Hauptfensters.</summary>
    public const double MindestHoehe = 500;

    /// <summary>
    /// Übernimmt die Lage, wenn das Fenster auf dem virtuellen Bildschirm greifbar bleibt, und hält die
    /// Mindestgröße ein; sonst null (dann zentriert das Fenster sich selbst).
    /// </summary>
    public static Fensterlage? Anpassen(Fensterlage? lage, Rect virtuellerBildschirm)
    {
        if (lage is null
            || !double.IsFinite(lage.Links) || !double.IsFinite(lage.Oben)
            || !double.IsFinite(lage.Breite) || !double.IsFinite(lage.Hoehe))
            return null;

        var breite = Math.Min(Math.Max(lage.Breite, MindestBreite), Math.Max(MindestBreite, virtuellerBildschirm.Width));
        var hoehe = Math.Min(Math.Max(lage.Hoehe, MindestHoehe), Math.Max(MindestHoehe, virtuellerBildschirm.Height));
        var fenster = new Rect(lage.Links, lage.Oben, breite, hoehe);
        var sichtbar = Rect.Intersect(fenster, virtuellerBildschirm);
        if (sichtbar.IsEmpty || sichtbar.Width < MindestSichtbar || sichtbar.Height < MindestSichtbar)
            return null;

        return lage with { Breite = breite, Hoehe = hoehe };
    }
}
