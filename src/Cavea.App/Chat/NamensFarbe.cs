using System.Collections.Concurrent;
using System.Globalization;
using System.Windows.Media;
using Cavea.App.Themen;

namespace Cavea.App.Chat;

/// <summary>
/// Namensfarben im Chat: Nutzerfarbe übernehmen und für Lesbarkeit aufhellen, bis sie auf jedem Chat-Hintergrund
/// (auch hervorgehobenen Zeilen und unter der Maus) den Mindestkontrast erreicht; ohne eigene Farbe vergibt Twitch
/// eine aus einer festen Palette, hier stabil aus dem Login abgeleitet.
/// </summary>
public static class NamensFarbe
{
    /// <summary>Alle Hintergründe, auf denen Namen stehen können (aus <see cref="Farbpalette"/>).</summary>
    public static IReadOnlyList<Color> Hintergruende => Farbpalette.ChatHintergruende;

    /// <summary>Mindestkontrast nach WCAG für normalen Text.</summary>
    public const double MindestKontrast = 4.5;

    private static readonly Color[] Palette =
    [
        Color.FromRgb(0xFF, 0x00, 0x00), Color.FromRgb(0x00, 0x00, 0xFF), Color.FromRgb(0x00, 0x80, 0x00),
        Color.FromRgb(0xB2, 0x22, 0x22), Color.FromRgb(0xFF, 0x7F, 0x50), Color.FromRgb(0x9A, 0xCD, 0x32),
        Color.FromRgb(0xFF, 0x45, 0x00), Color.FromRgb(0x2E, 0x8B, 0x57), Color.FromRgb(0xDA, 0xA5, 0x20),
        Color.FromRgb(0xD2, 0x69, 0x1E), Color.FromRgb(0x5F, 0x9E, 0xA0), Color.FromRgb(0x1E, 0x90, 0xFF),
        Color.FromRgb(0xFF, 0x69, 0xB4), Color.FromRgb(0x8A, 0x2B, 0xE2), Color.FromRgb(0x00, 0xFF, 0x7F),
    ];

    // Je Ausgangsfarbe einmal aufhellen; die Zahl verschiedener Farben im Chat ist klein.
    private static readonly ConcurrentDictionary<Color, Color> Zwischenspeicher = new();

    /// <summary>Lesbare Namensfarbe für einen Chatter.</summary>
    /// <param name="hex">Farbe aus dem Chat als „#RRGGBB“ oder null.</param>
    /// <param name="login">Login, aus dem ohne eigene Farbe eine Palettenfarbe abgeleitet wird.</param>
    public static Color Fuer(string? hex, string login)
    {
        var ausgang = Parsen(hex, out var farbe) ? farbe : Palettenfarbe(login);
        return Zwischenspeicher.GetOrAdd(ausgang, f => Aufhellen(f, Hintergruende, MindestKontrast));
    }

    /// <summary>Stabile Palettenfarbe für einen Login (FNV-1a, unabhängig vom Prozess).</summary>
    public static Color Palettenfarbe(string login)
    {
        var hash = 2166136261u;
        foreach (var zeichen in (login ?? string.Empty).ToLowerInvariant())
        {
            hash ^= zeichen;
            hash *= 16777619u;
        }

        return Palette[hash % (uint)Palette.Length];
    }

    /// <summary>
    /// Hellt die Farbe in HSL schrittweise auf, bis der Kontrast zu jedem der Hintergründe reicht; der Farbton bleibt.
    /// </summary>
    public static Color Aufhellen(Color farbe, IReadOnlyList<Color> hintergruende, double mindestKontrast)
    {
        ArgumentNullException.ThrowIfNull(hintergruende);
        if (KleinsterKontrast(farbe, hintergruende) >= mindestKontrast)
            return farbe;

        var (farbton, saettigung, helligkeit) = ZuHsl(farbe);
        var ergebnis = farbe;
        while (helligkeit < 1 && KleinsterKontrast(ergebnis, hintergruende) < mindestKontrast)
        {
            helligkeit = Math.Min(1, helligkeit + 0.02);
            ergebnis = AusHsl(farbton, saettigung, helligkeit);
        }

        return ergebnis;
    }

    /// <summary>Kleinster Kontrast der Farbe zu den Hintergründen, also der zum ungünstigsten.</summary>
    public static double KleinsterKontrast(Color farbe, IReadOnlyList<Color> hintergruende)
    {
        ArgumentNullException.ThrowIfNull(hintergruende);
        var kleinster = double.MaxValue;
        foreach (var hintergrund in hintergruende)
            kleinster = Math.Min(kleinster, Kontrast(farbe, hintergrund));
        return kleinster;
    }

    /// <summary>Kontrastverhältnis nach WCAG 2.x (1 bis 21).</summary>
    public static double Kontrast(Color a, Color b)
    {
        var la = RelativeLeuchtdichte(a);
        var lb = RelativeLeuchtdichte(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Liest „#RRGGBB“.</summary>
    public static bool Parsen(string? hex, out Color farbe)
    {
        farbe = default;
        if (hex is not { Length: 7 } || hex[0] != '#'
            || !uint.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var wert))
            return false;

        farbe = Color.FromRgb((byte)(wert >> 16), (byte)(wert >> 8), (byte)wert);
        return true;
    }

    private static double RelativeLeuchtdichte(Color c)
    {
        static double Kanal(byte wert)
        {
            var s = wert / 255d;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Kanal(c.R)) + (0.7152 * Kanal(c.G)) + (0.0722 * Kanal(c.B));
    }

    private static (double H, double S, double L) ZuHsl(Color c)
    {
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (max == min)
            return (0, 0, l);

        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h;
        if (max == r)
            h = ((g - b) / d) + (g < b ? 6 : 0);
        else if (max == g)
            h = ((b - r) / d) + 2;
        else
            h = ((r - g) / d) + 4;
        return (h / 6, s, l);
    }

    private static Color AusHsl(double h, double s, double l)
    {
        if (s == 0)
        {
            var grau = (byte)Math.Round(l * 255);
            return Color.FromRgb(grau, grau, grau);
        }

        static double Ton(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1d / 6) return p + ((q - p) * 6 * t);
            if (t < 1d / 2) return q;
            if (t < 2d / 3) return p + ((q - p) * ((2d / 3) - t) * 6);
            return p;
        }

        var q2 = l < 0.5 ? l * (1 + s) : l + s - (l * s);
        var p2 = (2 * l) - q2;
        return Color.FromRgb(
            (byte)Math.Round(Ton(p2, q2, h + (1d / 3)) * 255),
            (byte)Math.Round(Ton(p2, q2, h) * 255),
            (byte)Math.Round(Ton(p2, q2, h - (1d / 3)) * 255));
    }
}
