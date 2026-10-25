using System.ComponentModel;
using System.Globalization;
using System.Reflection;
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
/// Kompositionswurzel: Logging (Serilog, täglich, 14 Tage), globale Fehlerbehandlung, Generic Host mit allen
/// Diensten, Startablauf und geordnetes Herunterfahren.
/// </summary>
public partial class App : Application
{
    /// <summary>Höchstdauer je Schritt beim Beenden des Hosts.</summary>
    private static readonly TimeSpan HerunterfahrZeitlimit = TimeSpan.FromSeconds(5);

    private Serilog.Core.Logger? _serilog;
    private SerilogLoggerFactory? _loggerFabrik;
    private Microsoft.Extensions.Logging.ILogger? _logger;
    private GlobaleFehlerbehandlung? _fehlerbehandlung;
    private IHost? _host;
    private StartAblauf? _start;
    private int _herunterfahren;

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
        _logger.LogInformation("Cavea {Version} startet.", Assembly.GetExecutingAssembly().GetName().Version);

        try
        {
            _host = HostBauen(pfade, _serilog);
            await _host.StartAsync();
            _start = _host.Services.GetRequiredService<StartAblauf>();
            if (!await _start.AusfuehrenAsync(fenster => fenster.Closing += BeiHauptfensterSchliessen, CancellationToken.None))
                await HerunterfahrenAsync();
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
    protected override async void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        await HerunterfahrenAsync();
    }

    private static void KulturSetzen()
    {
        // Die Oberfläche ist deutsch, unabhängig von der Spracheinstellung von Windows.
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

        try
        {
            if (_start is { Hauptfenster: { } fenster, Haupt: { } haupt })
            {
                fenster.Closing -= BeiHauptfensterSchliessen;
                await haupt.BeendenAsync(fenster.FensterlageErmitteln());
            }

            if (_host is not null)
            {
                _host.Services.GetService<IDialogDienst>()?.NebenfensterSchliessen();
                await _host.StopAsync(CancellationToken.None).WaitAsync(HerunterfahrZeitlimit);
                if (_host is IAsyncDisposable asynchron)
                    await asynchron.DisposeAsync().AsTask().WaitAsync(HerunterfahrZeitlimit);
                else
                    _host.Dispose();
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
            _fehlerbehandlung?.Dispose();
            _loggerFabrik?.Dispose();
            _serilog?.Dispose();
            Shutdown();
        }
    }
}
