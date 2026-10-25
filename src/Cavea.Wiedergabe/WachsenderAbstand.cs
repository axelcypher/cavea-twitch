namespace Cavea.Wiedergabe;

/// <summary>Wartezeit vor dem nächsten Versuch nach wiederholten Fehlschlägen: 2, 5, 10, 20 s, danach immer 30 s.</summary>
internal static class WachsenderAbstand
{
    private static readonly TimeSpan[] Stufen =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(20),
        TimeSpan.FromSeconds(30),
    ];

    public static TimeSpan Hoechstens => Stufen[^1];

    /// <param name="fehlschlag">Wievielter Fehlschlag in Folge, ab 1.</param>
    public static TimeSpan Fuer(int fehlschlag)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fehlschlag, 1);
        return Stufen[Math.Min(fehlschlag, Stufen.Length) - 1];
    }
}
