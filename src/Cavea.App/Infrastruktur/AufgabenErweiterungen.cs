using Microsoft.Extensions.Logging;

namespace Cavea.App.Infrastruktur;

/// <summary>Hilfen für bewusst nicht abgewartete Aufgaben.</summary>
public static class AufgabenErweiterungen
{
    /// <summary>
    /// Lässt die Aufgabe weiterlaufen, ohne auf sie zu warten, und loggt einen Fehler, statt ihn unbeobachtet zu verlieren.
    /// Abbrüche gelten nicht als Fehler.
    /// </summary>
    public static void OhneWarten(this Task aufgabe, ILogger logger, string vorgang)
    {
        ArgumentNullException.ThrowIfNull(aufgabe);
        ArgumentNullException.ThrowIfNull(logger);
        aufgabe.ContinueWith(
            t => logger.LogError(t.Exception?.GetBaseException(), "{Vorgang} ist fehlgeschlagen.", vorgang),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
