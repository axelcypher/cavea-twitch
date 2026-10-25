using System.Globalization;

namespace Cavea.App.Infrastruktur;

/// <summary>Einheitliche deutsche Formatierung für Texte der Oberfläche.</summary>
public static class Anzeige
{
    /// <summary>Die Kultur der Oberfläche; unabhängig von der Spracheinstellung von Windows.</summary>
    public static CultureInfo Kultur { get; } = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Ganze Zahl mit Tausenderpunkten, z. B. „12.345“.</summary>
    public static string Zahl(int wert) => wert.ToString("N0", Kultur);

    /// <summary>Dauer knapp, z. B. „45 Sek.“, „10 Min.“, „1 Std. 30 Min.“, „2 Tage“.</summary>
    public static string Dauer(TimeSpan dauer)
    {
        if (dauer < TimeSpan.Zero)
            dauer = TimeSpan.Zero;

        if (dauer.TotalSeconds < 60)
            return $"{(int)dauer.TotalSeconds} Sek.";
        if (dauer.TotalMinutes < 60)
            return dauer.Seconds == 0 ? $"{(int)dauer.TotalMinutes} Min." : $"{(int)dauer.TotalMinutes} Min. {dauer.Seconds} Sek.";
        if (dauer.TotalHours < 24)
            return dauer.Minutes == 0 ? $"{(int)dauer.TotalHours} Std." : $"{(int)dauer.TotalHours} Std. {dauer.Minutes} Min.";

        var tage = (int)dauer.TotalDays;
        var tageText = tage == 1 ? "1 Tag" : $"{tage} Tage";
        return dauer.Hours == 0 ? tageText : $"{tageText} {dauer.Hours} Std.";
    }

    /// <summary>Laufzeit eines Streams, z. B. „2:05“ (Stunden:Minuten).</summary>
    public static string Laufzeit(TimeSpan dauer)
    {
        if (dauer < TimeSpan.Zero)
            dauer = TimeSpan.Zero;
        return $"{(int)dauer.TotalHours}:{dauer.Minutes:00}";
    }
}
