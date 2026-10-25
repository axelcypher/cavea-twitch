using Microsoft.Extensions.Logging;

namespace Cavea.Core.Gemeinsam;

/// <summary>
/// Löst Ereignisse so aus, dass ein fehlerhafter Empfänger weder andere Empfänger noch die auslösende Schleife stört.
/// Einheitlicher Weg für alle Dienste in Core, Wiedergabe und App.
/// </summary>
public static class Ereignisse
{
    public static void Ausloesen(EventHandler? ereignis, object absender, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(absender);
        ArgumentNullException.ThrowIfNull(logger);
        if (ereignis is null)
            return;

        foreach (var empfaenger in ereignis.GetInvocationList().Cast<EventHandler>())
        {
            try
            {
                empfaenger(absender, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Ein Ereignisempfänger von {Absender} hat eine Ausnahme ausgelöst.", absender.GetType().Name);
            }
        }
    }

    public static void Ausloesen<T>(EventHandler<T>? ereignis, object absender, T daten, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(absender);
        ArgumentNullException.ThrowIfNull(logger);
        if (ereignis is null)
            return;

        foreach (var empfaenger in ereignis.GetInvocationList().Cast<EventHandler<T>>())
        {
            try
            {
                empfaenger(absender, daten);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Ein Ereignisempfänger von {Absender} hat eine Ausnahme ausgelöst.", absender.GetType().Name);
            }
        }
    }
}
