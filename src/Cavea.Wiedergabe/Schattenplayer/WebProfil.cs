using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Cavea.Core.Ablage;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>
/// Das eine WebView2-Profil der App unter <see cref="CaveaPfade.WebView2Ordner"/>. Schattenplayer, Web-Anmeldung und
/// Kanalpunkte-Popout teilen sich darüber Cookies und Browserprozesse.
/// </summary>
/// <remarks>
/// <para>
/// An den UI-Thread gebunden, auf dem die WPF-Anwendung läuft (ohne Anwendung: der erzeugende Thread). Jeder andere
/// Aufrufer bekommt eine <see cref="InvalidOperationException"/>; nur <see cref="DisposeAsync"/> darf von überall kommen.
/// </para>
/// <para>
/// Endet der Browserprozess, legt der nächste Aufruf von <see cref="UmgebungAsync"/> eine neue Umgebung im selben
/// Ordner an. Für die Cookie-Prüfung hält das Profil einen unsichtbaren, leeren Controller, der beim ersten Aufruf
/// entsteht und bis zur Freigabe wiederverwendet wird.
/// </para>
/// </remarks>
public sealed class WebProfil : IWebProfil, IAsyncDisposable
{
    /// <summary>
    /// Ohne Nutzergeste würde Chromium den nicht stummgeschalteten Twitch-Player blockieren (ADR 0002). Die übrigen
    /// Schalter nehmen Chromium die Drosselung für Seiten im Hintergrund: Cavea läuft oft unbeachtet (mit Windows
    /// gestartet, Fenster versteckt oder auf einem anderen Desktop, Bildschirm gesperrt), und dann darf Chromium die
    /// Schattenplayer weder als verdeckt einstufen noch ihre Zeitgeber, Prozesse oder Videos ausbremsen.
    /// Die Schalter gelten für das ganze Profil, also auch für die sichtbaren WebViews von Anmeldung und Kanalpunkten.
    /// </summary>
    internal const string Browserargumente =
        "--autoplay-policy=no-user-gesture-required"
        + " --disable-background-timer-throttling"
        + " --disable-backgrounding-occluded-windows"
        + " --disable-renderer-backgrounding"
        + " --disable-features=CalculateNativeWinOcclusion,IntensiveWakeUpThrottling,"
        + "BackgroundVideoTrackOptimization,BackgroundVideoPauseOptimization";
    private static readonly TimeSpan Freigabefrist = TimeSpan.FromSeconds(5);

    private readonly Dispatcher _ui;
    private readonly ILogger<WebProfil> _logger;
    private Task<CoreWebView2Environment>? _umgebung;
    private Task<CoreWebView2Controller>? _pruefController;
    private Window? _pruefFenster;
    private int _freigegeben;

    public WebProfil(CaveaPfade pfade, ILogger<WebProfil> logger)
        : this(pfade, logger, UiThread.Ermitteln())
    {
    }

    internal WebProfil(CaveaPfade pfade, ILogger<WebProfil> logger, Dispatcher ui)
    {
        ArgumentNullException.ThrowIfNull(pfade);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(ui);
        Ordner = pfade.WebView2Ordner;
        _logger = logger;
        _ui = ui;
    }

    public string Ordner { get; }

    /// <exception cref="WebView2RuntimeNotFoundException">Wenn die WebView2-Runtime nicht installiert ist.</exception>
    /// <exception cref="InvalidOperationException">Außerhalb des UI-Threads.</exception>
    /// <exception cref="ObjectDisposedException">Nach der Freigabe.</exception>
    public Task<CoreWebView2Environment> UmgebungAsync()
    {
        VerwendungPruefen();
        var laufend = _umgebung;
        if (laufend is not null && !laufend.IsFaulted && !laufend.IsCanceled)
            return laufend;
        return _umgebung = UmgebungErzeugenAsync();
    }

    /// <summary>Prüft das Cookie „auth-token“ für twitch.tv über den wiederverwendeten, unsichtbaren Prüf-Controller.</summary>
    /// <exception cref="InvalidOperationException">Außerhalb des UI-Threads.</exception>
    /// <exception cref="ObjectDisposedException">Nach der Freigabe.</exception>
    public async Task<bool> IstBeiTwitchAngemeldetAsync()
    {
        VerwendungPruefen();
        for (var versuch = 1; ; versuch++)
        {
            var controller = await PruefControllerAsync();
            try
            {
                var angemeldet = await WebLoginCookie.PruefenAsync(controller.CoreWebView2.CookieManager);
                _logger.LogInformation("Web-Anmeldung bei Twitch: {Angemeldet}.", angemeldet ? "ja" : "nein");
                return angemeldet;
            }
            catch (Exception e) when (versuch == 1 && e is COMException or InvalidOperationException)
            {
                // Etwa nach dem Ende des Browserprozesses: einmal mit frischem Controller versuchen.
                _logger.LogDebug(e, "Prüf-Controller unbrauchbar; er wird neu angelegt.");
                PruefControllerVerwerfen();
            }
        }
    }

    /// <summary>
    /// Schließt den Prüf-Controller samt Fenster, auf dem UI-Thread. Mehrfach und von jedem Thread aufrufbar; nur der
    /// erste Aufruf tut etwas.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _freigegeben, 1) != 0)
            return;
        if (Volatile.Read(ref _pruefController) is null)
            return;

        if (!await UiThread.FreigabeAusfuehrenAsync(_ui, () => { PruefControllerVerwerfen(); return Task.CompletedTask; }, Freigabefrist))
            _logger.LogWarning("Der Prüf-Controller des Web-Profils ließ sich nicht auf dem UI-Thread schließen.");
    }

    private void VerwendungPruefen()
    {
        UiThread.Pruefen(_ui, nameof(WebProfil));
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _freigegeben) != 0, this);
    }

    private Task<CoreWebView2Controller> PruefControllerAsync()
    {
        var laufend = _pruefController;
        if (laufend is not null && !laufend.IsFaulted && !laufend.IsCanceled)
            return laufend;
        var neu = PruefControllerErzeugenAsync();
        Volatile.Write(ref _pruefController, neu);
        return neu;
    }

    private async Task<CoreWebView2Controller> PruefControllerErzeugenAsync()
    {
        var umgebung = await UmgebungAsync();
        var fenster = new Window { ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Width = 1, Height = 1 };
        try
        {
            var controller = await umgebung.CreateCoreWebView2ControllerAsync(new WindowInteropHelper(fenster).EnsureHandle());
            controller.IsVisible = false;
            if (Volatile.Read(ref _freigegeben) != 0)
            {
                // Während des Anlegens freigegeben: gleich wieder schließen.
                controller.Close();
                ObjectDisposedException.ThrowIf(true, this);
            }

            _pruefFenster = fenster;
            return controller;
        }
        catch
        {
            fenster.Close();
            throw;
        }
    }

    private void PruefControllerVerwerfen()
    {
        var aufgabe = Volatile.Read(ref _pruefController);
        Volatile.Write(ref _pruefController, null);
        var fenster = _pruefFenster;
        _pruefFenster = null;

        if (aufgabe is { IsCompletedSuccessfully: true })
        {
            try
            {
                aufgabe.Result.Close();
            }
            catch (Exception e) when (e is COMException or InvalidOperationException)
            {
                _logger.LogDebug(e, "Prüf-Controller war schon geschlossen.");
            }
        }

        fenster?.Close();
    }

    private async Task<CoreWebView2Environment> UmgebungErzeugenAsync()
    {
        try
        {
            Directory.CreateDirectory(Ordner);
            var optionen = new CoreWebView2EnvironmentOptions(additionalBrowserArguments: Browserargumente);
            var umgebung = await CoreWebView2Environment.CreateAsync(browserExecutableFolder: null, userDataFolder: Ordner, options: optionen);
            umgebung.BrowserProcessExited += (_, e) => BrowserprozessBeendet(umgebung, e.BrowserProcessExitKind);
            _logger.LogInformation("WebView2 {Version} mit Profil {Ordner} bereit.", umgebung.BrowserVersionString, Ordner);
            return umgebung;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Die WebView2-Umgebung ließ sich nicht anlegen.");
            throw;
        }
    }

    private void BrowserprozessBeendet(CoreWebView2Environment umgebung, CoreWebView2BrowserProcessExitKind art)
    {
        _logger.LogInformation("WebView2-Browserprozess beendet ({Art}).", art);
        if (_umgebung is not { IsCompletedSuccessfully: true } aktuell || !ReferenceEquals(aktuell.Result, umgebung))
            return;

        // Mit dem Browserprozess sind auch seine Controller tot; der nächste Aufruf legt alles neu an.
        _umgebung = null;
        PruefControllerVerwerfen();
    }
}
