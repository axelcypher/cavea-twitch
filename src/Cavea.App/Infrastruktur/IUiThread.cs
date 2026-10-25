using System.Windows.Threading;

namespace Cavea.App.Infrastruktur;

/// <summary>
/// Zentraler Wechsel auf den UI-Thread. Dienste aus Core und Wiedergabe melden Ereignisse auf Hintergrund-Threads;
/// die Oberfläche reicht sie ausschließlich hierüber an ihre ViewModels weiter.
/// </summary>
public interface IUiThread
{
    /// <summary>Ob der aufrufende Thread der UI-Thread ist.</summary>
    bool IstUiThread { get; }

    /// <summary>Führt die Aktion sofort aus, wenn der Aufrufer schon auf dem UI-Thread ist, sonst eingereiht.</summary>
    void Ausfuehren(Action aktion);

    /// <summary>
    /// Reiht die Aktion mit niedriger Priorität ein (nach Eingabe und Darstellung), auch vom UI-Thread aus.
    /// Für gebündelte, häufige Arbeit wie Chat-Batches und Animationstakte.
    /// </summary>
    void Einreihen(Action aktion);
}

/// <summary>UI-Thread über den WPF-Dispatcher.</summary>
public sealed class WpfUiThread : IUiThread
{
    private readonly Dispatcher _dispatcher;

    /// <param name="dispatcher">Dispatcher des UI-Threads.</param>
    public WpfUiThread(Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        _dispatcher = dispatcher;
    }

    /// <inheritdoc />
    public bool IstUiThread => _dispatcher.CheckAccess();

    /// <inheritdoc />
    public void Ausfuehren(Action aktion)
    {
        ArgumentNullException.ThrowIfNull(aktion);
        if (_dispatcher.CheckAccess())
        {
            aktion();
            return;
        }

        if (!_dispatcher.HasShutdownStarted)
            _dispatcher.BeginInvoke(DispatcherPriority.Normal, aktion);
    }

    /// <inheritdoc />
    public void Einreihen(Action aktion)
    {
        ArgumentNullException.ThrowIfNull(aktion);
        if (!_dispatcher.HasShutdownStarted)
            _dispatcher.BeginInvoke(DispatcherPriority.Background, aktion);
    }
}
