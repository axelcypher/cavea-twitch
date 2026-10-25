using Cavea.App.Infrastruktur;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Cavea.Wiedergabe.Schattenplayer;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Web.WebView2.Core;

namespace Cavea.App.Web;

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

    /// <summary>Adresse des Chat-Popouts für den Kanal.</summary>
    public Uri? Adresse => Kanal is null ? null : TwitchSeiten.ChatPopout(Kanal.Login);

    /// <summary>Titel für die Anzeige.</summary>
    public string Titel => Kanal is null ? "Kanalpunkte" : $"Kanalpunkte – {Kanal.Anzeigename}";

    /// <summary>WebView2-Umgebung des gemeinsamen Profils.</summary>
    public Task<CoreWebView2Environment> UmgebungAsync() => _profil.UmgebungAsync();

    /// <summary>Links außerhalb von twitch.tv öffnen sich im Standardbrowser.</summary>
    public void ExternOeffnen(Uri adresse) => _browser.Oeffnen(adresse);
}
