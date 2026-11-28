using Cavea.App.Infrastruktur;
using Cavea.Core.Updates;
using CommunityToolkit.Mvvm.Input;

namespace Cavea.App.Updates;

/// <summary>
/// Die Rückfrage vor einem Update: installierte und neue Version, Release-Notes, „Jetzt installieren“ und „Später“.
/// Eine Kopie ohne Installer bekommt statt „Jetzt installieren“ die Release-Seite.
/// </summary>
public sealed partial class UpdateBestaetigungViewModel : DialogViewModel
{
    /// <param name="release">Das angebotene Release.</param>
    /// <param name="aktuell">Die laufende Version.</param>
    /// <param name="installierbar">Ob diese Kopie per Installer installiert ist.</param>
    /// <param name="build">Die Buildnummer der laufenden Version (<see cref="AppVersion.Build"/>); 0 bei einem lokalen Build.</param>
    public UpdateBestaetigungViewModel(UpdateRelease release, string aktuell, bool installierbar, int build)
    {
        ArgumentNullException.ThrowIfNull(release);
        Release = release;
        Installierbar = installierbar;
        Titel = installierbar ? $"{release.Name} installieren?" : $"{release.Name} ist verfügbar";
        InstalliertText = $"Installiert ist Cavea {AppVersion.Anzeigen(aktuell, build)}.";
        Hinweis = installierbar
            ? "Cavea lädt den Installer, prüft ihn gegen die Prüfsummen des Releases und startet ihn. Windows fragt nach Administratorrechten; der Installer schließt Cavea und startet es danach wieder."
            : "Diese Kopie von Cavea ist nicht per Installer installiert und kann sich nicht selbst aktualisieren. Die neue Version gibt es auf der Release-Seite.";
        BestaetigenText = installierbar ? "Jetzt installieren" : "Release-Seite öffnen";
    }

    public UpdateRelease Release { get; }

    public bool Installierbar { get; }

    public string Titel { get; }

    public string InstalliertText { get; }

    public string Hinweis { get; }

    public string BestaetigenText { get; }

    /// <summary>Ob es Release-Notes gibt.</summary>
    public bool HatNotizen => !string.IsNullOrWhiteSpace(Release.Notizen);

    /// <summary>Die Wahl des Nutzers; ohne Wahl „Später“.</summary>
    public UpdateWahl Wahl { get; private set; } = UpdateWahl.Spaeter;

    [RelayCommand]
    private void Bestaetigen()
    {
        Wahl = Installierbar ? UpdateWahl.Installieren : UpdateWahl.SeiteOeffnen;
        Schliessen(true);
    }

    [RelayCommand]
    private void Spaeter()
    {
        Wahl = UpdateWahl.Spaeter;
        Schliessen(false);
    }
}
