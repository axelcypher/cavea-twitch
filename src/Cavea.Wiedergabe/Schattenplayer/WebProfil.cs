using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Cavea.Core.Ablage;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>
/// Das eine WebView2-Profil der App unter <see cref="CaveaPfade.WebView2Ordner"/>. Schattenplayer, Web-Anmeldung und
/// Kanalpunkte-Popout teilen sich darüber Cookies und Browserprozesse.
/// </summary>
/// <remarks>
/// Nur auf dem UI-Thread verwenden. Endet der Browserprozess, legt der nächste Aufruf von <see cref="UmgebungAsync"/>
/// eine neue Umgebung im selben Ordner an.
/// </remarks>
public sealed class WebProfil : IWebProfil
{
    private const string TwitchAdresse = "https://www.twitch.tv";

    // Ohne Nutzergeste würde Chromium den nicht stummgeschalteten Twitch-Player blockieren (ADR 0002).
    private const string Browserargumente = "--autoplay-policy=no-user-gesture-required";

    private readonly ILogger<WebProfil> _logger;
    private Task<CoreWebView2Environment>? _umgebung;

    public WebProfil(CaveaPfade pfade, ILogger<WebProfil> logger)
    {
        ArgumentNullException.ThrowIfNull(pfade);
        ArgumentNullException.ThrowIfNull(logger);
        Ordner = pfade.WebView2Ordner;
        _logger = logger;
    }

    public string Ordner { get; }

    /// <exception cref="WebView2RuntimeNotFoundException">Wenn die WebView2-Runtime nicht installiert ist.</exception>
    public Task<CoreWebView2Environment> UmgebungAsync()
    {
        var laufend = _umgebung;
        if (laufend is not null && !laufend.IsFaulted && !laufend.IsCanceled)
            return laufend;
        return _umgebung = UmgebungErzeugenAsync();
    }

    /// <summary>Prüft das Cookie „auth-token“ für twitch.tv über einen kurzlebigen, unsichtbaren Controller.</summary>
    public async Task<bool> IstBeiTwitchAngemeldetAsync()
    {
        var umgebung = await UmgebungAsync();
        var fenster = new Window { ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Width = 1, Height = 1 };
        CoreWebView2Controller? controller = null;
        try
        {
            var handle = new WindowInteropHelper(fenster).EnsureHandle();
            controller = await umgebung.CreateCoreWebView2ControllerAsync(handle);
            controller.IsVisible = false;
            var cookies = await controller.CoreWebView2.CookieManager.GetCookiesAsync(TwitchAdresse);
            var angemeldet = cookies.Any(cookie => cookie.Name == "auth-token" && !string.IsNullOrEmpty(cookie.Value));
            _logger.LogInformation("Web-Anmeldung bei Twitch: {Angemeldet}.", angemeldet ? "ja" : "nein");
            return angemeldet;
        }
        finally
        {
            try
            {
                controller?.Close();
            }
            catch (Exception e) when (e is COMException or InvalidOperationException)
            {
                _logger.LogDebug(e, "Prüf-Controller war schon geschlossen.");
            }

            fenster.Close();
        }
    }

    private async Task<CoreWebView2Environment> UmgebungErzeugenAsync()
    {
        try
        {
            Directory.CreateDirectory(Ordner);
            var optionen = new CoreWebView2EnvironmentOptions(additionalBrowserArguments: Browserargumente);
            var umgebung = await CoreWebView2Environment.CreateAsync(browserExecutableFolder: null, userDataFolder: Ordner, options: optionen);
            umgebung.BrowserProcessExited += (_, e) =>
            {
                _logger.LogInformation("WebView2-Browserprozess beendet ({Art}).", e.BrowserProcessExitKind);
                if (_umgebung is { IsCompletedSuccessfully: true } aktuell && ReferenceEquals(aktuell.Result, umgebung))
                    _umgebung = null;
            };
            _logger.LogInformation("WebView2 {Version} mit Profil {Ordner} bereit.", umgebung.BrowserVersionString, Ordner);
            return umgebung;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Die WebView2-Umgebung ließ sich nicht anlegen.");
            throw;
        }
    }
}
