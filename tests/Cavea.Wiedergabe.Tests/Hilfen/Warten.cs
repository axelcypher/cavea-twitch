using System.Diagnostics;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Hilfen;

internal static class Warten
{
    private static readonly TimeSpan Frist = TimeSpan.FromSeconds(10);

    /// <summary>Wartet, bis die Bedingung gilt; Hintergrundabläufe der Wiedergabe laufen asynchron.</summary>
    public static async Task BisAsync(Func<bool> bedingung, string beschreibung)
    {
        var uhr = Stopwatch.StartNew();
        while (!bedingung())
        {
            if (uhr.Elapsed > Frist)
                Assert.Fail($"Zeitüberschreitung beim Warten auf: {beschreibung}");
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }
}
