using Cavea.App.Infrastruktur;
using Cavea.Core.Twitch;
using Cavea.Wiedergabe.Schattenplayer;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace Cavea.App.Web;

/// <summary>Web-Anmeldung bei twitch.tv im gemeinsamen Profil; schließt sich, sobald der Login besteht.</summary>
public sealed partial class WebAnmeldungViewModel : DialogViewModel
{
    private readonly IWebProfil _profil;
    private readonly IBrowserStarter _browser;
    private readonly ILogger<WebAnmeldungViewModel> _logger;
    private bool _prueft;
    private bool _fertig;

    /// <summary>Initialisiert die Anmeldung im gemeinsamen Web-Profil.</summary>
    public WebAnmeldungViewModel(IWebProfil profil, IBrowserStarter browser, ILogger<WebAnmeldungViewModel> logger)
    {
        _profil = profil;
        _browser = browser;
        _logger = logger;
    }

    /// <summary>Aktuelle Fehlermeldung für die Anzeige.</summary>
    [ObservableProperty]
    public partial string? Fehler { get; set; }

    /// <summary>Startadresse der Seite.</summary>
    public static Uri Adresse => TwitchSeiten.Anmeldung;

    /// <summary>WebView2-Umgebung des gemeinsamen Profils.</summary>
    public Task<CoreWebView2Environment> UmgebungAsync() => _profil.UmgebungAsync();

    /// <summary>Prüft den Login, etwa nach jeder Navigation; schließt bei Erfolg.</summary>
    /// <param name="istAngemeldetAsync">Die Prüfung selbst, im Fenster über die Cookies des eigenen WebView2.</param>
    public async Task PruefenAsync(Func<Task<bool>> istAngemeldetAsync)
    {
        ArgumentNullException.ThrowIfNull(istAngemeldetAsync);
        if (_prueft || _fertig)
            return;

        _prueft = true;
        try
        {
            if (await istAngemeldetAsync())
            {
                _fertig = true;
                _logger.LogInformation("Web-Anmeldung bei Twitch erkannt.");
                Schliessen(true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            _logger.LogWarning(ex, "Web-Anmeldung ließ sich nicht prüfen.");
            Fehler = Fehlertexte.MitVorgang("Der Anmeldestatus ließ sich nicht prüfen", ex);
        }
        finally
        {
            _prueft = false;
        }
    }

    /// <summary>Die Seite konnte nicht geladen werden (z. B. WebView2 fehlt oder kein Netz).</summary>
    public void LadefehlerMelden(string meldung) => Fehler = meldung;

    /// <summary>Links außerhalb von twitch.tv öffnen sich im Standardbrowser statt im Anmeldefenster.</summary>
    public void ExternOeffnen(Uri adresse) => _browser.Oeffnen(adresse);

    [RelayCommand]
    private void Abbrechen() => Schliessen(false);
}
