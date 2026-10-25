using System.Runtime.InteropServices;
using Cavea.App.Infrastruktur;
using Cavea.Core.Twitch;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Cavea.App.Web;

/// <summary>
/// Gemeinsame Regeln für eingebettete Twitch-Seiten (Web-Anmeldung, Kanalpunkte-Popout): WebView2 im gemeinsamen
/// Profil starten und nur twitch.tv im Fenster erlauben; alles andere öffnet der Standardbrowser.
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden (WebView2).</remarks>
public static class TwitchNavigationsschutz
{
    /// <summary>Startet WebView2 mit der Umgebung des gemeinsamen Profils.</summary>
    /// <param name="browser">Das Steuerelement im Fenster.</param>
    /// <param name="umgebung">Liefert die Umgebung des gemeinsamen Profils.</param>
    /// <param name="vorgang">Anfang des Fehlertexts, z. B. „Die Anmeldeseite ließ sich nicht öffnen“.</param>
    /// <returns>null bei Erfolg, sonst ein Fehlertext für die Anzeige im Fenster.</returns>
    public static async Task<string?> StartenAsync(WebView2 browser, Func<Task<CoreWebView2Environment>> umgebung, string vorgang)
    {
        ArgumentNullException.ThrowIfNull(browser);
        ArgumentNullException.ThrowIfNull(umgebung);
        try
        {
            await browser.EnsureCoreWebView2Async(await umgebung());
            return null;
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or InvalidOperationException or ArgumentException or COMException)
        {
            return Fehlertexte.MitVorgang(vorgang, ex);
        }
    }

    /// <summary>
    /// Lenkt Navigationen und neue Fenster außerhalb von twitch.tv in den Standardbrowser um. Eingebettete Frames
    /// (Werbung, Player) bleiben unberührt; es geht nur um die Seite selbst.
    /// </summary>
    /// <returns>Meldet die Ereignisse beim Freigeben wieder ab.</returns>
    public static IDisposable Anbinden(CoreWebView2 kern, Action<Uri> externOeffnen)
    {
        ArgumentNullException.ThrowIfNull(kern);
        ArgumentNullException.ThrowIfNull(externOeffnen);
        return new Bindung(kern, externOeffnen);
    }

    /// <summary>Ob die Seite im eingebetteten Fenster bleiben darf.</summary>
    /// <param name="adresse">Ziel der Navigation.</param>
    /// <param name="externesZiel">Bei false die Adresse für den Standardbrowser, sofern es eine http(s)-Adresse ist.</param>
    public static bool ImFensterErlaubt(string? adresse, out Uri? externesZiel)
    {
        externesZiel = null;
        if (!Uri.TryCreate(adresse, UriKind.Absolute, out var ziel))
            return false;
        if (TwitchSeiten.IstTwitch(ziel))
            return true;

        externesZiel = ExternesZiel(adresse);
        return false;
    }

    /// <summary>Adresse für den Standardbrowser; nur http und https, sonst null (etwa javascript: oder file:).</summary>
    public static Uri? ExternesZiel(string? adresse) =>
        Uri.TryCreate(adresse, UriKind.Absolute, out var ziel) && (ziel.Scheme == Uri.UriSchemeHttps || ziel.Scheme == Uri.UriSchemeHttp)
            ? ziel
            : null;

    private sealed class Bindung : IDisposable
    {
        private readonly CoreWebView2 _kern;
        private readonly Action<Uri> _externOeffnen;
        private bool _geloest;

        public Bindung(CoreWebView2 kern, Action<Uri> externOeffnen)
        {
            _kern = kern;
            _externOeffnen = externOeffnen;
            _kern.NavigationStarting += BeiNavigation;
            _kern.NewWindowRequested += BeiNeuemFenster;
        }

        public void Dispose()
        {
            if (_geloest)
                return;
            _geloest = true;
            try
            {
                _kern.NavigationStarting -= BeiNavigation;
                _kern.NewWindowRequested -= BeiNeuemFenster;
            }
            catch (Exception ex) when (ex is InvalidOperationException or COMException)
            {
                // Der Browserprozess ist schon fort; dann gibt es auch keine Ereignisse mehr.
            }
        }

        private void BeiNavigation(object? sender, CoreWebView2NavigationStartingEventArgs e)
        {
            if (ImFensterErlaubt(e.Uri, out var externesZiel))
                return;

            e.Cancel = true;
            if (externesZiel is not null)
                _externOeffnen(externesZiel);
        }

        private void BeiNeuemFenster(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
            if (ExternesZiel(e.Uri) is { } ziel)
                _externOeffnen(ziel);
        }
    }
}
