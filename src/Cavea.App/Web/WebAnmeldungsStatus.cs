using Cavea.App.Infrastruktur;
using Cavea.Wiedergabe.Schattenplayer;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Web;

/// <summary>
/// Ob das gemeinsame WebView2-Profil bei twitch.tv angemeldet ist. Ohne diese Web-Anmeldung zählen die
/// Schattenplayer keine Punkte, und das Kanalpunkte-Popout kann nichts einlösen.
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden (WebView2).</remarks>
public sealed partial class WebAnmeldungsStatus : ObservableObject
{
    /// <summary>Hinweis für die Statusleiste.</summary>
    public const string Warnung = "Web-Anmeldung fehlt – Schattenplayer zählen ohne Login keine Punkte";

    private readonly IWebProfil _profil;
    private readonly IDialogDienst _dialoge;
    private readonly ILogger<WebAnmeldungsStatus> _logger;

    /// <summary>Initialisiert die Überwachung der Web-Anmeldung.</summary>
    public WebAnmeldungsStatus(IWebProfil profil, IDialogDienst dialoge, ILogger<WebAnmeldungsStatus> logger)
    {
        _profil = profil;
        _dialoge = dialoge;
        _logger = logger;
    }

    /// <summary>true/false nach einer Prüfung; null, solange unbekannt oder die Prüfung scheiterte.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FehltAnmeldung), nameof(StatusText))]
    public partial bool? IstAngemeldet { get; private set; }

    /// <summary>Aktuelle Fehlermeldung für die Anzeige.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial string? Fehler { get; private set; }

    /// <summary>Ob die Statusleiste den Hinweis zeigen soll.</summary>
    public bool FehltAnmeldung => IstAngemeldet == false;

    /// <summary>Anzeigetext zum Status der Web-Anmeldung.</summary>
    public string StatusText => IstAngemeldet switch
    {
        true => "Bei twitch.tv angemeldet",
        false => "Nicht bei twitch.tv angemeldet",
        null => Fehler ?? "Wird geprüft …",
    };

    /// <summary>Fragt das Profil, ob ein twitch.tv-Login besteht.</summary>
    public async Task<bool> PruefenAsync()
    {
        try
        {
            IstAngemeldet = await _profil.IstBeiTwitchAngemeldetAsync();
            Fehler = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Web-Anmeldung ließ sich nicht prüfen.");
            Fehler = $"WebView2 ist nicht verfügbar: {ex.Message}";
            IstAngemeldet = null;
        }

        return IstAngemeldet == true;
    }

    /// <summary>Prüft und öffnet bei fehlendem Login die Web-Anmeldung.</summary>
    /// <returns>true, wenn danach ein Login besteht.</returns>
    public async Task<bool> SicherstellenAsync()
    {
        if (await PruefenAsync())
            return true;
        if (Fehler is not null)
            return false;

        _dialoge.WebAnmeldungZeigen();
        return await PruefenAsync();
    }

    [RelayCommand]
    private async Task AnmeldenAsync()
    {
        _dialoge.WebAnmeldungZeigen();
        await PruefenAsync();
    }
}
