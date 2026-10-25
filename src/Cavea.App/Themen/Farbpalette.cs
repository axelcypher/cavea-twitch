using System.Windows.Media;

namespace Cavea.App.Themen;

/// <summary>
/// Farben, die auch der Code braucht. Einzige Quelle: <c>Themen/Farben.xaml</c> bezieht sie per <c>x:Static</c>,
/// damit Oberfläche und Berechnungen (etwa der Kontrast der Namensfarben) nie auseinanderlaufen.
/// </summary>
public static class Farbpalette
{
    /// <summary>Grundfläche von Chat, Dialogen und Listen.</summary>
    public static readonly Color Flaeche = Color.FromRgb(0x18, 0x18, 0x1B);

    /// <summary>Schwacher Text, etwa Ersatztexte für Bilder, die sich nicht laden ließen.</summary>
    public static readonly Color TextSchwach = Color.FromRgb(0x8F, 0x8F, 0x99);

    /// <summary>Hintergrund unter der Maus.</summary>
    public static readonly Color Schwebe = Color.FromRgb(0x2A, 0x2A, 0x30);

    /// <summary>Ränder und Trennlinien, auch der Fensterrand unter Windows 11.</summary>
    public static readonly Color Rand = Color.FromRgb(0x3A, 0x3A, 0x40);

    /// <summary>Chat-Zeile mit Erwähnung oder Hervorhebungswort.</summary>
    public static readonly Color ChatHervorhebung = Color.FromRgb(0x3D, 0x1E, 0x28);

    /// <summary>Mit Kanalpunkten hervorgehobene Nachricht.</summary>
    public static readonly Color ChatPunkte = Color.FromRgb(0x2A, 0x22, 0x45);

    /// <summary>Abo, Raid, Ankündigung.</summary>
    public static readonly Color ChatHinweis = Color.FromRgb(0x20, 0x1B, 0x30);

    /// <summary>Fläche hinter Erfolgsmeldungen, etwa „Tracking zählt“.</summary>
    public static readonly Color ErfolgFlaeche = Color.FromRgb(0x14, 0x51, 0x3F);

    /// <summary>Fläche hinter Fehlermeldungen, etwa „Tracking gestört“.</summary>
    public static readonly Color FehlerFlaeche = Color.FromRgb(0x5A, 0x1E, 0x1E);

    /// <summary>Alle Hintergründe, auf denen Namen im Chat stehen können; Namensfarben müssen auf jedem lesbar sein.</summary>
    public static IReadOnlyList<Color> ChatHintergruende { get; } = [Flaeche, Schwebe, ChatHervorhebung, ChatPunkte, ChatHinweis];
}
