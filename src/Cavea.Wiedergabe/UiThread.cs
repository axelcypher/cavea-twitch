using System.Windows;
using System.Windows.Threading;

namespace Cavea.Wiedergabe;

/// <summary>Bindung der WebView2-Dienste an den UI-Thread, auf dem sie entstanden sind.</summary>
internal static class UiThread
{
    /// <summary>
    /// Dispatcher der WPF-Anwendung, gleich auf welchem Thread der DI-Container den Dienst erzeugt; ohne Anwendung
    /// (Werkzeuge, Tests) der Dispatcher des erzeugenden Threads.
    /// </summary>
    public static Dispatcher Ermitteln() => Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

    /// <exception cref="InvalidOperationException">Wenn der Aufruf nicht vom Thread des Dispatchers kommt.</exception>
    public static void Pruefen(Dispatcher dispatcher, string dienst)
    {
        if (!dispatcher.CheckAccess())
        {
            throw new InvalidOperationException(
                $"{dienst} ist nur auf dem UI-Thread zu verwenden (Thread {dispatcher.Thread.ManagedThreadId}), " +
                $"der Aufruf kam von Thread {Environment.CurrentManagedThreadId}.");
        }
    }

    /// <summary>
    /// Führt eine Freigabe auf dem UI-Thread aus: direkt, wenn der Aufrufer schon dort ist, sonst über den Dispatcher
    /// mit Frist. Läuft der Dispatcher nicht mehr, unterbleibt sie; WebView2 endet dann mit dem Prozess.
    /// </summary>
    /// <returns>false, wenn die Freigabe nicht stattfand (Dispatcher beendet oder Frist überschritten).</returns>
    public static async Task<bool> FreigabeAusfuehrenAsync(Dispatcher dispatcher, Func<Task> freigabe, TimeSpan frist)
    {
        if (dispatcher.CheckAccess())
        {
            await freigabe();
            return true;
        }

        if (dispatcher.HasShutdownStarted)
            return false;

        try
        {
            await dispatcher.InvokeAsync(freigabe).Task.Unwrap().WaitAsync(frist);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }
}
