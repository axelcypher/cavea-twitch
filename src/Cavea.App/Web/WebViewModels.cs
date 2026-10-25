using Cavea.App.Infrastruktur;
using Cavea.Core.Kanaele;
using Cavea.Wiedergabe.Schattenplayer;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace Cavea.App.Web;

/// <summary>Regeln für Navigation in eingebetteten Twitch-Seiten.</summary>
public static class TwitchAdressen
{
    /// <summary>Ob die Adresse zu twitch.tv gehört (inklusive Unterdomains wie id.twitch.tv).</summary>
    public static bool IstTwitch(Uri? adresse) =>
        adresse is { IsAbsoluteUri: true, Scheme: "https" }
        && (adresse.Host.Equals("twitch.tv", StringComparison.OrdinalIgnoreCase)
            || adresse.Host.EndsWith(".twitch.tv", StringComparison.OrdinalIgnoreCase));

    /// <summary>Offizielles Chat-Popout eines Kanals, über das Kanalpunkte eingelöst werden.</summary>
    public static Uri Popout(Kanal kanal)
    {
        ArgumentNullException.ThrowIfNull(kanal);
        return new Uri($"https://www.twitch.tv/popout/{Uri.EscapeDataString(kanal.Login)}/chat?popout=");
    }

    /// <summary>Anmeldeseite von twitch.tv.</summary>
    public static Uri Anmeldung { get; } = new("https://www.twitch.tv/login");
}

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
    public Uri Adresse => TwitchAdressen.Anmeldung;

    /// <summary>WebView2-Umgebung des gemeinsamen Profils.</summary>
    public Task<CoreWebView2Environment> UmgebungAsync() => _profil.UmgebungAsync();

    /// <summary>Prüft den Login, etwa nach jeder Navigation; schließt bei Erfolg.</summary>
    public async Task PruefenAsync()
    {
        if (_prueft || _fertig)
            return;

        _prueft = true;
        try
        {
            if (await _profil.IstBeiTwitchAngemeldetAsync())
            {
                _fertig = true;
                Schliessen(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Web-Anmeldung ließ sich nicht prüfen.");
            Fehler = $"Der Anmeldestatus ließ sich nicht prüfen: {ex.Message}";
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

/// <summary>Kanalpunkte-Popout: das offizielle Twitch-Chat-Popout im gemeinsamen Profil.</summary>
public sealed partial class KanalpunkteViewModel : ObservableObject
{
    private readonly IWebProfil _profil;
    private readonly IBrowserStarter _browser;

    /// <summary>Initialisiert die Kanalpunkteansicht mit dem Web-Profil.</summary>
    public KanalpunkteViewModel(IWebProfil profil, IBrowserStarter browser)
    {
        _profil = profil;
        _browser = browser;
    }

    /// <summary>Zugeordneter Twitch-Kanal.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Adresse), nameof(Titel))]
    public partial Kanal? Kanal { get; set; }

    /// <summary>Aktuelle Fehlermeldung für die Anzeige.</summary>
    [ObservableProperty]
    public partial string? Fehler { get; set; }

    /// <summary>Adresse der darzustellenden Ressource.</summary>
    public Uri? Adresse => Kanal is null ? null : TwitchAdressen.Popout(Kanal);

    /// <summary>Titel für die Anzeige.</summary>
    public string Titel => Kanal is null ? "Kanalpunkte" : $"Kanalpunkte – {Kanal.Anzeigename}";

    /// <summary>WebView2-Umgebung des gemeinsamen Profils.</summary>
    public Task<CoreWebView2Environment> UmgebungAsync() => _profil.UmgebungAsync();

    /// <summary>Links außerhalb von twitch.tv öffnen sich im Standardbrowser.</summary>
    public void ExternOeffnen(Uri adresse) => _browser.Oeffnen(adresse);
}
