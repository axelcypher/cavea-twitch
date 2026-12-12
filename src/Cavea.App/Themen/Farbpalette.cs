using System.Windows.Media;

namespace Cavea.App.Themen;

/// <summary>
/// Deckende Entsprechungen der durchscheinenden Farben aus <c>Themen/Farben.xaml</c>, gemischt über dem
/// Fenstergrund <see cref="Fenster"/>. Der Code braucht sie dort, wo nur deckende Farben Sinn ergeben: Kontrast der
/// Namensfarben im Chat, Fensterrand des Desktop Window Managers, Ersatztext von Bildern.
/// </summary>
/// <remarks>
/// Farben.xaml ist die Quelle der Pinsel (Weiß-Stufen über dem Schleier). <c>FarbpaletteTests</c> prüft, dass jede
/// Entsprechung hier der Mischung des Pinsels über <see cref="Fenster"/> gleicht (±1 je Kanal), damit Oberfläche und
/// Berechnungen nicht auseinanderlaufen.
/// </remarks>
public static class Farbpalette
{
    /// <summary>Fenstergrund ohne Glas und Tönung des Schleiers.</summary>
    public static readonly Color Fenster = Color.FromRgb(0x16, 0x16, 0x16);

    /// <summary>Grundfläche von Chat, Listen und Karten (Weiß 4 %).</summary>
    public static readonly Color Flaeche = Color.FromRgb(0x1F, 0x1F, 0x1F);

    /// <summary>Schwacher Text, etwa Ersatztexte für Bilder, die sich nicht laden ließen.</summary>
    public static readonly Color TextSchwach = Color.FromRgb(0x8B, 0x8B, 0x8B);

    /// <summary>Hintergrund unter der Maus (Weiß 12 %).</summary>
    public static readonly Color Schwebe = Color.FromRgb(0x32, 0x32, 0x32);

    /// <summary>Ränder und Trennlinien (Weiß 10 %), auch der Fensterrand unter Windows 11.</summary>
    public static readonly Color Rand = Color.FromRgb(0x2D, 0x2D, 0x2D);

    /// <summary>Chat-Zeile mit Erwähnung oder Hervorhebungswort (Weiß 10 %).</summary>
    public static readonly Color ChatHervorhebung = Color.FromRgb(0x2D, 0x2D, 0x2D);

    /// <summary>Mit Kanalpunkten hervorgehobene Nachricht (Info 12 %).</summary>
    public static readonly Color ChatPunkte = Color.FromRgb(0x24, 0x27, 0x2B);

    /// <summary>Abo, Raid, Ankündigung und eigene Nachrichten (Weiß 6 %).</summary>
    public static readonly Color ChatHinweis = Color.FromRgb(0x24, 0x24, 0x24);

    /// <summary>Fläche hinter Erfolgsmeldungen, etwa „Tracking zählt“ (Erfolg 12 %).</summary>
    public static readonly Color ErfolgFlaeche = Color.FromRgb(0x23, 0x2A, 0x24);

    /// <summary>Fläche hinter Fehlermeldungen, etwa „Tracking gestört“ (Fehler 12 %).</summary>
    public static readonly Color FehlerFlaeche = Color.FromRgb(0x2E, 0x22, 0x22);

    /// <summary>Alle Hintergründe, auf denen Namen im Chat stehen können; Namensfarben müssen auf jedem lesbar sein.</summary>
    public static IReadOnlyList<Color> ChatHintergruende { get; } = [Flaeche, Schwebe, ChatHervorhebung, ChatPunkte, ChatHinweis];

    /// <summary>Deckende Farbe, die entsteht, wenn <paramref name="oben"/> (mit Alpha) über <paramref name="unten"/> liegt.</summary>
    public static Color Mischen(Color oben, Color unten)
    {
        var anteil = oben.A / 255.0;
        return Color.FromRgb(Kanal(oben.R, unten.R), Kanal(oben.G, unten.G), Kanal(oben.B, unten.B));

        byte Kanal(byte o, byte u) => (byte)Math.Round(u + ((o - u) * anteil), MidpointRounding.AwayFromZero);
    }
}
