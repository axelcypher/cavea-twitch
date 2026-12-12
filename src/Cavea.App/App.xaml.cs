using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using Cavea.App.Infrastruktur;
using Cavea.App.Start;
using Cavea.Core.Ablage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using Serilog.Extensions.Logging;

namespace Cavea.App;

/// <summary>
/// Kompositionswurzel: Logging (Serilog, täglich, 14 Tage), globale Fehlerbehandlung, Einzelinstanz samt Startbefehl
/// (<c>--kanal</c>, siehe <see cref="Startbefehl"/>), Generic Host mit allen Diensten, Startablauf und geordnetes Herunterfahren.
/// </summary>
public partial class App : Application, IDisposable
{
    /// <summary>Höchstdauer je Schritt beim Beenden des Hosts.</summary>
    private static readonly TimeSpan HerunterfahrZeitlimit = TimeSpan.FromSeconds(5);

    /// <summary>So lange wartet eine weitere Instanz auf die Kanal-Weitergabe der ersten.</summary>
    private static readonly TimeSpan WeitergabeFrist = TimeSpan.FromSeconds(3);

    private static int _kulturGesetzt;

    private Serilog.Core.Logger? _serilog;
    private SerilogLoggerFactory? _loggerFabrik;
    private Microsoft.Extensions.Logging.ILogger? _logger;
    private GlobaleFehlerbehandlung? _fehlerbehandlung;
    private Einzelinstanz? _einzelinstanz;
    private KanalWeitergabe? _weitergabe;
    private readonly KanalAnfragen _kanalAnfragen = new();
    private readonly CancellationTokenSource _beenden = new();
    private IHost? _host;
    private StartAblauf? _start;
    private int _herunterfahren;
    private int _entsorgt;

    /// <inheritdoc />
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        KulturSetzen();

        var pfade = new CaveaPfade();
        _serilog = LoggingErzeugen(pfade);
        _loggerFabrik = new SerilogLoggerFactory(_serilog);
        _logger = _loggerFabrik.CreateLogger<App>();
        _fehlerbehandlung = new GlobaleFehlerbehandlung(this, _loggerFabrik.CreateLogger<GlobaleFehlerbehandlung>(), pfade.LogOrdner, () => _serilog.Dispose());

        try
        {
            var befehl = Startbefehl.Lesen(e.Args);
            if (befehl.Unbekannt.Count > 0)
                _logger.LogWarning("Unbekannte Argumente übergangen: {Argumente}", string.Join(" | ", befehl.Unbekannt));
            if (!EinzelinstanzSichern(befehl))
                return;

            _logger.LogInformation("Cavea {Version} startet.", Updates.AppVersion.Anzeige);
            // Nach einem Update per MSI startet der Neustart-Manager Cavea wieder.
            Updates.WindowsUpdateSystem.NeustartAnmelden(_logger);
            _host = HostBauen(pfade, _serilog);
            await _host.StartAsync();
            _start = _host.Services.GetRequiredService<StartAblauf>();
            if (!await _start.AusfuehrenAsync(fenster => fenster.Closing += BeiHauptfensterSchliessen, CancellationToken.None))
            {
                await HerunterfahrenAsync();
                return;
            }

            // Ab jetzt öffnet Cavea angefragte Kanäle (eigener Startbefehl, weitere Instanzen), auch die gesammelten.
            var starter = _host.Services.GetRequiredService<KanalStarter>();
            _kanalAnfragen.Bereit(login => Dispatcher.BeginInvoke(() => AngefragtenKanalOeffnen(starter, login)));
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Cavea konnte nicht starten.");
            MessageBox.Show(
                $"Cavea konnte nicht starten:\n\n{ex.GetBaseException().Message}\n\nEinzelheiten stehen im Protokoll unter\n{pfade.LogOrdner}",
                "Cavea",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            await HerunterfahrenAsync();
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Hält Windows nicht auf: Die Fensterlage ist dank laufender Speicherung schon gesichert; hier wird nur noch das
    /// geordnete Herunterfahren angestoßen, so weit Windows dafür Zeit lässt.
    /// </remarks>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        _logger?.LogInformation("Die Windows-Sitzung endet ({Grund}).", e.ReasonSessionEnding);
        if (_logger is not null)
            HerunterfahrenAsync().OhneWarten(_logger, "Beim Abmelden von Windows beenden");
    }

    /// <summary>Gibt Logging, Fehlerbehandlung und Einzelinstanz frei; mehrfacher Aufruf ist harmlos.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _entsorgt, 1) != 0)
            return;

        // Den Host gibt HerunterfahrenAsync asynchron frei; hier bleibt er nur übrig, wenn der Start vorher scheiterte.
        Interlocked.Exchange(ref _host, null)?.Dispose();
        _weitergabe?.Dispose();
        _einzelinstanz?.Dispose();
        _beenden.Dispose();
        _fehlerbehandlung?.Dispose();
        _loggerFabrik?.Dispose();
        _serilog?.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Die Oberfläche ist deutsch, unabhängig von der Spracheinstellung von Windows; einmal je Prozess.</summary>
    internal static void KulturSetzen()
    {
        if (Interlocked.Exchange(ref _kulturGesetzt, 1) != 0)
            return;

        CultureInfo.DefaultThreadCurrentCulture = Anzeige.Kultur;
        CultureInfo.DefaultThreadCurrentUICulture = Anzeige.Kultur;
        CultureInfo.CurrentCulture = Anzeige.Kultur;
        CultureInfo.CurrentUICulture = Anzeige.Kultur;
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(Anzeige.Kultur.IetfLanguageTag)));
    }

    private static Serilog.Core.Logger LoggingErzeugen(CaveaPfade pfade)
    {
        Directory.CreateDirectory(pfade.LogOrdner);
        return new LoggerConfiguration()
#if DEBUG
            .MinimumLevel.Debug()
#else
            .MinimumLevel.Information()
#endif
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.File(
                Path.Combine(pfade.LogOrdner, "cavea-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}",
                formatProvider: CultureInfo.InvariantCulture)
            .CreateLogger();
    }

    /// <summary>
    /// Läuft Cavea schon, bekommt die laufende Instanz die Kanäle des Startbefehls (oder wird nur geweckt) und diese
    /// beendet sich. Die erste Instanz nimmt ab jetzt Kanäle weiterer Instanzen an und merkt sich die eigenen.
    /// </summary>
    /// <returns>true, wenn dies die einzige Instanz ist.</returns>
    private bool EinzelinstanzSichern(Startbefehl befehl)
    {
        try
        {
            _einzelinstanz = new Einzelinstanz(Einzelinstanz.StandardMutexName, Einzelinstanz.StandardWeckName, _logger!);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException)
        {
            // Etwa wenn Cavea schon mit Administratorrechten läuft: Ohne Prüfung nicht starten, aber auch nicht unsichtbar hängen bleiben.
            _logger!.LogCritical(ex, "Die Einzelinstanz-Prüfung ist gescheitert.");
            MessageBox.Show(
                $"Cavea konnte nicht prüfen, ob es bereits läuft:\n\n{ex.Message}\n\nLäuft Cavea vielleicht schon mit Administratorrechten? " +
                "Dann bitte dort weiterarbeiten oder jene Instanz zuerst beenden.",
                "Cavea",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Dispose();
            Shutdown();
            return false;
        }

        if (_einzelinstanz.IstErste)
        {
            _einzelinstanz.Geweckt += (_, _) => Dispatcher.BeginInvoke(FensterNachVorne);
            _einzelinstanz.Zuhoeren();
            _weitergabe = KanalWeitergabe.Empfangen(KanalWeitergabe.StandardName(), _kanalAnfragen.Anfragen, _logger!);
            foreach (var login in befehl.Kanaele)
                _kanalAnfragen.Anfragen(login);
            return true;
        }

        if (befehl.Kanaele.Count > 0)
        {
            _logger!.LogInformation("Cavea läuft bereits; die laufende Instanz öffnet {Kanaele}.", string.Join(", ", befehl.Kanaele));
            Einzelinstanz.VordergrundFreigeben();
            _ = KanalWeitergabe.Senden(KanalWeitergabe.StandardName(), befehl.Kanaele, WeitergabeFrist, _logger!);
        }
        else
        {
            _logger!.LogInformation("Cavea läuft bereits; die laufende Instanz wird nach vorne geholt.");
        }

        // Auch nach dem Weiterreichen: Steckt die laufende Instanz noch in Einrichtung oder Anmeldung, öffnet sie den Kanal
        // erst danach, ihr Dialog soll aber jetzt nach vorne kommen.
        _einzelinstanz.ErsteWecken();

        Dispose();
        Shutdown();
        return false;
    }

    /// <summary>Holt das Fenster nach vorne und öffnet den angefragten Kanal; auf dem UI-Thread.</summary>
    private void AngefragtenKanalOeffnen(KanalStarter starter, string login)
    {
        if (Volatile.Read(ref _herunterfahren) != 0)
            return;
        FensterNachVorne();
        starter.OeffnenAsync(login, _beenden.Token).OhneWarten(_logger!, $"Kanal „{login}“ öffnen");
    }

    /// <summary>Holt das oberste sichtbare Fenster (Hauptfenster oder einen offenen Startdialog) nach vorne.</summary>
    private void FensterNachVorne()
    {
        var fenster = Windows.OfType<Window>().LastOrDefault(f => f.IsVisible && f.IsActive)
            ?? Windows.OfType<Window>().LastOrDefault(f => f.IsVisible && f.OwnedWindows.Count == 0)
            ?? MainWindow;
        if (fenster is null)
            return;

        if (fenster.WindowState == WindowState.Minimized)
            fenster.WindowState = WindowState.Normal;
        fenster.Show();
        fenster.Activate();

        // Kurz „oben halten“ holt das Fenster auch dann nach vorne, wenn Windows es sonst nur in der Taskleiste blinken ließe.
        fenster.Topmost = true;
        fenster.Topmost = false;
        fenster.Focus();
    }

    private IHost HostBauen(CaveaPfade pfade, Serilog.ILogger serilog)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
        {
            ApplicationName = "Cavea",
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Logging.ClearProviders();
        builder.Logging.AddSerilog(serilog, dispose: false);
        builder.Services.AddCaveaApp(pfade, Dispatcher);
        return builder.Build();
    }

    private async void BeiHauptfensterSchliessen(object? sender, CancelEventArgs e)
    {
        // Erst geordnet herunterfahren (Fensterlage speichern, Streams und Schattenplayer freigeben), dann schließen.
        if (Volatile.Read(ref _herunterfahren) == 2)
            return;
        e.Cancel = true;
        await HerunterfahrenAsync();
    }

    /// <summary>Gibt alles in sinnvoller Reihenfolge frei und beendet die App; mehrfacher Aufruf ist harmlos.</summary>
    private async Task HerunterfahrenAsync()
    {
        if (Interlocked.CompareExchange(ref _herunterfahren, 1, 0) != 0)
            return;

        // Sofort freigeben, vor dem ersten await: Startet der Nutzer Cavea während des Herunterfahrens neu, wird die neue
        // Instanz die erste, statt nur diese zu wecken und sich wieder zu beenden; und keine weitere Instanz reicht noch
        // einen Kanal an diese hier weiter, die ihn nicht mehr öffnet.
        _weitergabe?.Dispose();
        _einzelinstanz?.Dispose();

        try
        {
            await _beenden.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            // Schon freigegeben: Es läuft nichts mehr, das abzubrechen wäre.
        }

        try
        {
            // Freigaberegel (docs/architektur.md): Was am UI-Thread hängt, gibt HauptViewModel.BeendenAsync hier auf dem
            // UI-Thread frei; alle Singletons gibt danach der Container auf einem Pool-Thread frei.
            if (_start is { Hauptfenster: { } fenster, Haupt: { } haupt })
            {
                fenster.Closing -= BeiHauptfensterSchliessen;
                await haupt.BeendenAsync(fenster.FensterlageErmitteln());
            }

            if (Interlocked.Exchange(ref _host, null) is { } host)
            {
                host.Services.GetService<IDialogDienst>()?.NebenfensterSchliessen();
                await host.StopAsync(CancellationToken.None).WaitAsync(HerunterfahrZeitlimit);
                await Task.Run(async () =>
                {
                    if (host is IAsyncDisposable asynchron)
                        await asynchron.DisposeAsync();
                    else
                        host.Dispose();
                }).WaitAsync(HerunterfahrZeitlimit);
            }
        }
        catch (TimeoutException ex)
        {
            _logger?.LogWarning(ex, "Herunterfahren dauerte zu lange; Cavea beendet sich trotzdem.");
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Fehler beim Herunterfahren.");
        }
        finally
        {
            Volatile.Write(ref _herunterfahren, 2);
            _logger?.LogInformation("Cavea beendet.");
            Dispose();
            Shutdown();
        }
    }
}
