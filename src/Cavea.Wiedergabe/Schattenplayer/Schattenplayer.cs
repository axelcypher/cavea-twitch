using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Cavea.Core.Gemeinsam;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>
/// Unsichtbare, stumme Twitch-Kanalseite in 160p mit eingeklapptem Chat, damit Twitch Watchtime, Streaks und
/// Kanalpunkte erfasst (ADR 0002). Die App führt den <see cref="CoreWebView2Controller"/> selbst: Sein Fenster wird
/// nie gezeigt, er meldet sich aber als sichtbar, sonst startet Twitchs Player nicht.
/// </summary>
/// <remarks>
/// Nur auf dem UI-Thread verwenden. Fällt ein WebView2-Prozess aus oder lädt die Seite nicht, wird der Schattenplayer
/// mit wachsendem Abstand neu aufgebaut; zählt er zu lange nicht, lädt er die Seite neu.
/// </remarks>
internal sealed class Schattenplayer : ISchattenplayer
{
    private static readonly TimeSpan Pruefabstand = TimeSpan.FromSeconds(15);
    private static readonly System.Drawing.Rectangle Flaeche = new(0, 0, 1280, 720);

    // Läuft vor jedem Seitenskript: Qualität 160p, Ton an (stumm schaltet WebView2) und eingeklappte Chat-Spalte,
    // genau so, wie Twitch diese Einstellungen selbst in localStorage ablegt.
    // Außerdem sieht die Seite sich immer als sichtbar: Stuft Chromium sie doch als versteckt ein (Fenster verdeckt,
    // auf einem anderen Desktop, Bildschirm gesperrt), pausiert Twitchs Player sonst oder zählt nicht. Den echten
    // Zustand liefert window.__caveaEchteSichtbarkeit() für das Log.
    internal const string Vorbereitung = """
        (() => {
          if (!location.hostname.endsWith('twitch.tv')) return;
          try {
            localStorage.setItem('video-quality', JSON.stringify({ default: '160p30' }));
            localStorage.setItem('video-muted', JSON.stringify({ default: false }));
            localStorage.setItem('TwitchCache:Layout', JSON.stringify({
              resource: { isSocialColumnClosedByUserAction: false, isRightColumnClosedByUserAction: true },
              time: Date.now(),
            }));
          } catch (e) {}
          try {
            const echt = Object.getOwnPropertyDescriptor(Document.prototype, 'visibilityState');
            Object.defineProperty(window, '__caveaEchteSichtbarkeit', {
              value: () => (echt && echt.get ? echt.get.call(document) : 'unbekannt'),
            });
            Object.defineProperty(Document.prototype, 'visibilityState', { configurable: true, get: () => 'visible' });
            Object.defineProperty(Document.prototype, 'hidden', { configurable: true, get: () => false });
            window.addEventListener('visibilitychange', e => e.stopImmediatePropagation(), true);
          } catch (e) {}
        })();
        """;

    // Ein Aufruf, damit beide Werte von derselben Seite stammen; Ergebnis ist ein JSON-String.
    private const string SichtbarkeitAbfrage = """
        (() => {
          const sichtbarkeit = typeof window.__caveaEchteSichtbarkeit === 'function' ? window.__caveaEchteSichtbarkeit() : 'unbekannt';
          const videos = Array.from(document.querySelectorAll('video'));
          const video = videos.length === 0 ? 'kein Video' : videos.map(v => (v.paused ? 'pausiert' : 'läuft')).join('/');
          return 'Chromium-Sichtbarkeit ' + sichtbarkeit + ', Video ' + video;
        })()
        """;

    private readonly IWebProfil _profil;
    private readonly ILogger _logger;
    private readonly TimeProvider _zeit;
    private readonly SchattenplayerUeberwachung _ueberwachung;
    private readonly DispatcherTimer _pruefung;
    private readonly DispatcherTimer _neuaufbau;
    private Window? _fenster;
    private CoreWebView2Controller? _controller;
    private TrackingMitschnitt? _mitschnitt;
    private int _aufbau;
    private int _fehlschlaege;
    private bool _freigegeben;

    public Schattenplayer(Kanal kanal, IWebProfil profil, ILogger logger, TimeProvider zeit)
    {
        ArgumentNullException.ThrowIfNull(kanal);
        ArgumentNullException.ThrowIfNull(profil);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(zeit);
        TwitchLogin.Pruefen(kanal.Login);

        Kanal = kanal;
        _profil = profil;
        _logger = logger;
        _zeit = zeit;
        _ueberwachung = new SchattenplayerUeberwachung(zeit.GetUtcNow());
        _pruefung = new DispatcherTimer(DispatcherPriority.Background) { Interval = Pruefabstand };
        _pruefung.Tick += (_, _) => Pruefen();
        _neuaufbau = new DispatcherTimer(DispatcherPriority.Background);
        _neuaufbau.Tick += (_, _) =>
        {
            _neuaufbau.Stop();
            if (!_freigegeben)
                _ = AufbauenAsync();
        };
    }

    public Kanal Kanal { get; }

    public SchattenplayerZustand Zustand => _ueberwachung.Zustand;

    public int MinutenGezaehlt => _ueberwachung.Minuten;

    public DateTimeOffset? LetzteMinute => _ueberwachung.LetzteMinute;

    public string? Fehlermeldung { get; private set; }

    public event EventHandler? Geaendert;

    public void Starten()
    {
        ObjectDisposedException.ThrowIf(_freigegeben, this);
        _pruefung.Start();
        _ = AufbauenAsync();
    }

    public ValueTask DisposeAsync()
    {
        if (_freigegeben)
            return ValueTask.CompletedTask;

        _freigegeben = true;
        _aufbau++;
        _pruefung.Stop();
        _neuaufbau.Stop();
        Abbauen();
        _logger.LogInformation("Schattenplayer für {Kanal} beendet ({Minuten} minute-watched).", Kanal.Login, MinutenGezaehlt);
        return ValueTask.CompletedTask;
    }

    /// <summary>Legt Fenster, Controller und Mitschnitt an und lädt die Kanalseite; ein späterer Aufbau löst diesen ab.</summary>
    private async Task AufbauenAsync()
    {
        var aufbau = ++_aufbau;
        Abbauen();

        Window? fenster = null;
        CoreWebView2Controller? controller = null;
        TrackingMitschnitt? mitschnitt = null;
        try
        {
            var umgebung = await _profil.UmgebungAsync();
            if (Abgeloest(aufbau))
                return;

            fenster = VerstecktesFenster();
            controller = await umgebung.CreateCoreWebView2ControllerAsync(new WindowInteropHelper(fenster).Handle);
            if (Abgeloest(aufbau))
                return;

            controller.IsVisible = true;
            controller.Bounds = Flaeche;
            var web = controller.CoreWebView2;
            web.IsMuted = true;
            web.Settings.AreDefaultContextMenusEnabled = false;
            web.Settings.AreBrowserAcceleratorKeysEnabled = false;
            web.Settings.IsStatusBarEnabled = false;
            web.Settings.IsZoomControlEnabled = false;
            await web.AddScriptToExecuteOnDocumentCreatedAsync(Vorbereitung);

            mitschnitt = new TrackingMitschnitt(web, Kanal.Id, _logger);
            mitschnitt.MinuteGezaehlt += MinuteGezaehlt;
            await mitschnitt.StartenAsync();
            if (Abgeloest(aufbau))
                return;

            web.NavigationCompleted += NavigationAbgeschlossen;
            web.ProcessFailed += ProzessAusgefallen;
            web.NewWindowRequested += (_, e) => e.Handled = true;

            (_fenster, _controller, _mitschnitt) = (fenster, controller, mitschnitt);
            (fenster, controller, mitschnitt) = (null, null, null);
            _ueberwachung.SeiteGeladen(_zeit.GetUtcNow());
            _logger.LogInformation("Schattenplayer für {Kanal} lädt die Kanalseite.", Kanal.Login);
            web.Navigate(TwitchSeiten.Kanalseite(Kanal.Login).AbsoluteUri);
            Melden();
        }
        catch (WebView2RuntimeNotFoundException e)
        {
            // Ohne Runtime hilft kein neuer Versuch; erst ein neuer Start nach der Installation.
            if (Abgeloest(aufbau))
                return;
            _logger.LogError(e, "Die WebView2-Runtime fehlt.");
            Fehlgeschlagen("Die WebView2-Runtime fehlt; ohne sie zählen keine Schattenplayer.", neuAufbauen: false);
        }
        catch (Exception e)
        {
            if (Abgeloest(aufbau))
                return;
            _logger.LogError(e, "Schattenplayer für {Kanal} ließ sich nicht aufbauen.", Kanal.Login);
            Fehlgeschlagen("Der Schattenplayer ließ sich nicht starten.");
        }
        finally
        {
            // Nur, was nicht übernommen wurde (abgelöster oder gescheiterter Aufbau).
            mitschnitt?.Dispose();
            Schliessen(controller, fenster);
        }
    }

    private bool Abgeloest(int aufbau) => _freigegeben || aufbau != _aufbau;

    private Window VerstecktesFenster()
    {
        var fenster = new Window
        {
            Title = $"Cavea-Schattenplayer {Kanal.Login}",
            Width = Flaeche.Width,
            Height = Flaeche.Height,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
        };

        // Nur das Fensterhandle anlegen; gezeigt wird das Fenster nie.
        new WindowInteropHelper(fenster).EnsureHandle();
        return fenster;
    }

    private void MinuteGezaehlt(object? sender, MinuteWatched minute)
    {
        if (_freigegeben || !ReferenceEquals(sender, _mitschnitt))
            return;
        _fehlschlaege = 0;
        Fehlermeldung = null;
        _ueberwachung.MinuteGezaehlt(_zeit.GetUtcNow());
        Melden();
    }

    private void NavigationAbgeschlossen(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_freigegeben || !ReferenceEquals(sender, _controller?.CoreWebView2))
            return;
        if (e.IsSuccess)
        {
            _logger.LogInformation("Kanalseite von {Kanal} geladen.", Kanal.Login);
            return;
        }

        // Abgebrochen wird eine Navigation durch das eigene Neuladen.
        if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
            return;
        _logger.LogWarning("Kanalseite von {Kanal} ließ sich nicht laden ({Status}).", Kanal.Login, e.WebErrorStatus);
        Fehlgeschlagen("Die Twitch-Kanalseite ließ sich nicht laden.");
    }

    private void ProzessAusgefallen(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (_freigegeben || !ReferenceEquals(sender, _controller?.CoreWebView2))
            return;
        _logger.LogWarning(
            "WebView2-Prozess des Schattenplayers für {Kanal} ausgefallen: {Art} ({Grund}, Code {Code}).",
            Kanal.Login, e.ProcessFailedKind, e.Reason, e.ExitCode);

        // GPU- und Hilfsprozesse startet WebView2 selbst neu; die Seite selbst ist nur bei diesen Arten verloren.
        if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited
            or CoreWebView2ProcessFailedKind.RenderProcessExited
            or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
        {
            Fehlgeschlagen("Der Browserprozess des Schattenplayers ist ausgefallen.");
        }
    }

    private void Pruefen()
    {
        if (_freigegeben)
            return;

        var ergebnis = _ueberwachung.Pruefen(_zeit.GetUtcNow());
        // Nur beim Wechsel auf „zählt nicht“ (nach 2 Minuten), nicht beim Neuladen nach 5 Minuten: Dort würde die
        // Abfrage schon die neu ladende Seite treffen.
        if (ergebnis == UeberwachungsErgebnis.Geaendert && _controller is not null)
            _ = SichtbarkeitProtokollierenAsync(_controller.CoreWebView2);

        if (ergebnis == UeberwachungsErgebnis.NeuLaden && _controller is not null)
        {
            _logger.LogWarning(
                "Seit über {Minuten} Minuten kein minute-watched von {Kanal}; die Kanalseite wird neu geladen.",
                SchattenplayerUeberwachung.NeuLadenNach.TotalMinutes, Kanal.Login);
            try
            {
                _controller.CoreWebView2.Reload();
            }
            catch (Exception e) when (e is COMException or InvalidOperationException)
            {
                _logger.LogWarning(e, "Neuladen für {Kanal} gescheitert.", Kanal.Login);
                Fehlgeschlagen("Die Twitch-Kanalseite ließ sich nicht neu laden.");
                return;
            }
        }

        if (ergebnis != UeberwachungsErgebnis.Unveraendert)
            Melden();
    }

    /// <summary>
    /// Schreibt ins Log, wie Chromium die Seite gerade wirklich einstuft und ob das Video läuft; hilft, wenn ein
    /// Schattenplayer nicht zählt.
    /// </summary>
    private async Task SichtbarkeitProtokollierenAsync(CoreWebView2 web)
    {
        try
        {
            var antwort = await web.ExecuteScriptAsync(SichtbarkeitAbfrage);
            if (_freigegeben)
                return;
            var befund = JsonSerializer.Deserialize<string>(antwort) ?? "unbekannt";
            _logger.LogInformation("Schattenplayer für {Kanal}: Zustand {Zustand}, {Befund}.", Kanal.Login, Zustand, befund);
        }
        catch (Exception e)
        {
            // Läuft ohne Warten: Nichts darf hier entkommen. Während eines Neuladens geht die Abfrage oft verloren.
            _logger.LogDebug(e, "Sichtbarkeit des Schattenplayers für {Kanal} ließ sich nicht abfragen.", Kanal.Login);
        }
    }

    private void Fehlgeschlagen(string meldung, bool neuAufbauen = true)
    {
        Fehlermeldung = meldung;
        _ueberwachung.Fehlgeschlagen();
        _aufbau++;
        Abbauen();
        if (!neuAufbauen)
        {
            Melden();
            return;
        }

        _fehlschlaege++;
        var abstand = WachsenderAbstand.Fuer(_fehlschlaege);
        _logger.LogInformation("Schattenplayer für {Kanal} wird in {Sekunden} s neu aufgebaut.", Kanal.Login, (int)abstand.TotalSeconds);
        _neuaufbau.Stop();
        _neuaufbau.Interval = abstand;
        _neuaufbau.Start();
        Melden();
    }

    private void Abbauen()
    {
        if (_mitschnitt is not null)
        {
            _mitschnitt.MinuteGezaehlt -= MinuteGezaehlt;
            _mitschnitt.Dispose();
            _mitschnitt = null;
        }

        Schliessen(_controller, _fenster);
        _controller = null;
        _fenster = null;
    }

    private void Schliessen(CoreWebView2Controller? controller, Window? fenster)
    {
        try
        {
            controller?.Close();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            _logger.LogDebug(e, "WebView2-Controller für {Kanal} war schon geschlossen.", Kanal.Login);
        }

        fenster?.Close();
    }

    private void Melden() => Ereignisse.Ausloesen(Geaendert, this, _logger);
}

/// <summary>Erzeugt echte <see cref="Schattenplayer"/> im gemeinsamen Web-Profil.</summary>
internal sealed class SchattenplayerFabrik(IWebProfil profil, ILoggerFactory loggerFactory, TimeProvider zeit) : ISchattenplayerFabrik
{
    public ISchattenplayer Erzeugen(Kanal kanal) =>
        new Schattenplayer(kanal, profil, loggerFactory.CreateLogger<Schattenplayer>(), zeit);
}
