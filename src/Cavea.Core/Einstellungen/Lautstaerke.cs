namespace Cavea.Core.Einstellungen;

/// <summary>Einziger gültiger Bereich der Lautstärke, für Einstellungen, Wiedergabe und Oberfläche.</summary>
public static class Lautstaerke
{
    public const int Min = 0;

    public const int Max = 100;

    /// <summary>Beschneidet einen Wert auf <see cref="Min"/> bis <see cref="Max"/>.</summary>
    public static int Begrenzen(int wert) => Math.Clamp(wert, Min, Max);
}
