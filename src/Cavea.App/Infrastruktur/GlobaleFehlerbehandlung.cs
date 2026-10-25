using System.Windows;
using System.Windows.Threading;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Infrastruktur;

/// <summary>
/// Fängt unbehandelte Ausnahmen aus Dispatcher, Tasks und AppDomain ab: loggen, verständlich melden und
/// weiterlaufen, wo es möglich ist. Zeigt auch unerwartete Fehler nicht abgewarteter Aufgaben
/// (<see cref="AufgabenErweiterungen.UnerwarteterFehler"/>), die dort schon protokolliert wurden.
/// </summary>
public sealed class GlobaleFehlerbehandlung : IDisposable
{
    private readonly Application _app;
    private readonly ILogger _logger;
    private readonly string _logOrdner;
    private readonly Action _vorProzessende;
    private bool _meldungOffen;

    /// <param name="app">Die laufende Anwendung.</param>
    /// <param name="logger">Ziel aller Fehlerprotokolle.</param>
    /// <param name="logOrdner">Wird in der Meldung genannt, damit Nutzer das Protokoll finden.</param>
    /// <param name="vorProzessende">Wird aufgerufen, bevor ein nicht abfangbarer Fehler den Prozess beendet (Log leeren).</param>
    public GlobaleFehlerbehandlung(Application app, ILogger logger, string logOrdner, Action vorProzessende)
    {
        _app = app;
        _logger = logger;
        _logOrdner = logOrdner;
        _vorProzessende = vorProzessende;
        _app.DispatcherUnhandledException += BeiDispatcherFehler;
        TaskScheduler.UnobservedTaskException += BeiUnbeobachtetemTaskFehler;
        AppDomain.CurrentDomain.UnhandledException += BeiAppDomainFehler;
        AufgabenErweiterungen.UnerwarteterFehler += BeiHintergrundFehler;
    }

    /// <summary>Formuliert die Meldung für Nutzer: Twitch-Fehler sind schon verständlich, andere bekommen Kontext.</summary>
    public static string Meldungstext(Exception fehler, string logOrdner)
    {
        ArgumentNullException.ThrowIfNull(fehler);
        var basis = fehler.GetBaseException();
        if (basis is TwitchFehler twitch)
            return twitch.Message;

        var einleitung = fehler is HintergrundFehler { Vorgang.Length: > 0 } hintergrund
            ? $"„{hintergrund.Vorgang}“ ist unerwartet fehlgeschlagen:"
            : "Es ist ein unerwarteter Fehler aufgetreten:";
        return $"{einleitung}\n\n{basis.Message}\n\n" +
               $"Cavea läuft weiter. Einzelheiten stehen im Protokoll unter\n{logOrdner}";
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _app.DispatcherUnhandledException -= BeiDispatcherFehler;
        TaskScheduler.UnobservedTaskException -= BeiUnbeobachtetemTaskFehler;
        AppDomain.CurrentDomain.UnhandledException -= BeiAppDomainFehler;
        AufgabenErweiterungen.UnerwarteterFehler -= BeiHintergrundFehler;
    }

    private void BeiDispatcherFehler(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger.LogError(e.Exception, "Unbehandelter Fehler auf dem UI-Thread.");
        e.Handled = true;
        MeldungZeigen(e.Exception);
    }

    private void BeiUnbeobachtetemTaskFehler(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _logger.LogError(e.Exception, "Unbeobachteter Fehler in einer Hintergrundaufgabe.");
        e.SetObserved();

        // Kommt auf dem Finalizer-Thread; die Meldung erscheint auf dem UI-Thread.
        var fehler = e.Exception;
        if (!_app.Dispatcher.HasShutdownStarted)
            _app.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => MeldungZeigen(fehler));
    }

    // Schon protokolliert (OhneWarten); hier nur noch zeigen, auf dem UI-Thread.
    private void BeiHintergrundFehler(object? sender, HintergrundFehler fehler)
    {
        if (!_app.Dispatcher.HasShutdownStarted)
            _app.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => MeldungZeigen(fehler));
    }

    /// <summary>Zeigt die Meldung auf dem UI-Thread; Folgefehler während einer offenen Meldung werden nur protokolliert.</summary>
    private void MeldungZeigen(Exception fehler)
    {
        if (_meldungOffen)
            return;

        _meldungOffen = true;
        try
        {
            var besitzer = _app.Windows.OfType<Window>().FirstOrDefault(f => f.IsActive);
            var text = Meldungstext(fehler, _logOrdner);
            if (besitzer is not null)
                MessageBox.Show(besitzer, text, "Cavea", MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                MessageBox.Show(text, "Cavea", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _meldungOffen = false;
        }
    }

    private void BeiAppDomainFehler(object sender, UnhandledExceptionEventArgs e)
    {
        _logger.LogCritical(e.ExceptionObject as Exception, "Nicht abfangbarer Fehler; Cavea wird beendet: {Beendet}", e.IsTerminating);
        if (!e.IsTerminating)
            return;

        _vorProzessende();
        var meldung = e.ExceptionObject is Exception ex ? ex.GetBaseException().Message : "Unbekannter Fehler";
        MessageBox.Show(
            $"Cavea muss wegen eines schweren Fehlers beendet werden:\n\n{meldung}\n\nEinzelheiten stehen im Protokoll unter\n{_logOrdner}",
            "Cavea",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}
