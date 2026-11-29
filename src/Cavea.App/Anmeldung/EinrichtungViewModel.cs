using System.Text.RegularExpressions;
using Cavea.App.Infrastruktur;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Einstellungen;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Anmeldung;

/// <summary>Einrichtungsdialog: eigene Twitch-Anwendung registrieren und deren Client-ID eintragen.</summary>
public sealed partial class EinrichtungViewModel : DialogViewModel
{
    /// <summary>Hier legt man die eigene Twitch-Anwendung an.</summary>
    public static readonly Uri KonsolenAdresse = new("https://dev.twitch.tv/console/apps/create");

    private readonly IEinstellungen _einstellungen;
    private readonly IBrowserStarter _browser;
    private readonly ILogger<EinrichtungViewModel> _logger;

    /// <summary>Initialisiert die Einrichtung der Twitch-Anwendung.</summary>
    public EinrichtungViewModel(IEinstellungen einstellungen, IBrowserStarter browser, ILogger<EinrichtungViewModel> logger)
    {
        _einstellungen = einstellungen;
        _browser = browser;
        _logger = logger;
        ClientId = einstellungen.Aktuell.TwitchClientId ?? string.Empty;
        TresorHinweis = Zugangstexte.Fehlt(Zugangstabelle.Verweis(einstellungen.Aktuell, Zugang.TwitchClientId))
            + " Steht die Client-ID dort, entfällt diese Einrichtung beim nächsten Start.";
    }

    /// <summary>Der Weg ohne Eingabe: welcher Eintrag im Windows-Tresor fehlt und wer ihn anlegt.</summary>
    public string TresorHinweis { get; }

    /// <summary>Client-ID der Twitch-Anwendung.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SpeichernCommand))]
    public partial string ClientId { get; set; }

    /// <summary>Aktuelle Fehlermeldung für die Anzeige.</summary>
    [ObservableProperty]
    public partial string? Fehler { get; set; }

    /// <summary>Prüft das Format einer Client-ID (Buchstaben und Ziffern, 20 bis 50 Zeichen).</summary>
    public static string? ClientIdPruefen(string? clientId)
    {
        var wert = clientId?.Trim() ?? string.Empty;
        if (wert.Length == 0)
            return "Bitte die Client-ID eintragen.";
        return ClientIdMuster().IsMatch(wert)
            ? null
            : "Die Client-ID besteht aus 20 bis 50 Buchstaben und Ziffern, ohne Leerzeichen.";
    }

    partial void OnClientIdChanged(string value) => Fehler = null;

    [RelayCommand]
    private void KonsoleOeffnen() => _browser.Oeffnen(KonsolenAdresse);

    [RelayCommand(CanExecute = nameof(KannSpeichern))]
    private async Task SpeichernAsync()
    {
        Fehler = ClientIdPruefen(ClientId);
        if (Fehler is not null)
            return;

        var wert = ClientId.Trim();
        try
        {
            await _einstellungen.AendernAsync(e => e with { TwitchClientId = wert }, CancellationToken.None);
            Schliessen(true);
        }
        catch (IOException ex)
        {
            _logger.LogError(ex, "Client-ID ließ sich nicht speichern.");
            Fehler = $"Die Einstellungen ließen sich nicht speichern: {ex.Message}";
        }
    }

    private bool KannSpeichern() => !string.IsNullOrWhiteSpace(ClientId);

    [RelayCommand]
    private void Abbrechen() => Schliessen(false);

    [GeneratedRegex("^[A-Za-z0-9]{20,50}$")]
    private static partial Regex ClientIdMuster();
}
