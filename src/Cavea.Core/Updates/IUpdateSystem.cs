namespace Cavea.Core.Updates;

/// <summary>Die Teile des Betriebssystems, die der Updater braucht (in Tests eine Fälschung, in der App Windows und WPF).</summary>
public interface IUpdateSystem
{
    /// <summary>Ob diese Kopie per Installer (MSI) installiert ist; nur dann wird sie ersetzt.</summary>
    bool Installierbar { get; }

    /// <summary>
    /// Fragt, ob <paramref name="release"/> installiert werden soll (bei <paramref name="installierbar"/> = false: ob
    /// seine Seite geöffnet werden soll). Wartet auf die Antwort.
    /// </summary>
    Task<UpdateWahl> BestaetigenAsync(UpdateRelease release, string aktuell, bool installierbar, CancellationToken ct);

    /// <summary>Öffnet eine Webseite im Standardbrowser.</summary>
    void SeiteOeffnen(string adresse);

    /// <summary>
    /// Der Ordner für Installer und Protokoll, ausgehend vom Download-Ordner des Nutzers.
    /// </summary>
    /// <exception cref="UpdateFehler">Wenn Updates so nicht installiert werden dürfen (etwa mit Administratorrechten).</exception>
    string Ordner(string downloads) => downloads;

    /// <summary>
    /// Startet den Installer mit den normalen Rechten des Nutzers (Windows fragt nach Administratorrechten), schreibt
    /// sein Protokoll nach <paramref name="protokoll"/> und wartet auf ihn. Die Datei muss beim Start noch die
    /// SHA-256-Prüfsumme <paramref name="sha256"/> haben und darf sich bis zu seinem Ende nicht ändern.
    /// </summary>
    /// <returns>Den Exit-Code des Installers. (Gelingt die Installation, beendet er Cavea meist vorher.)</returns>
    /// <exception cref="UpdateFehler">Wenn der Installer nicht startet oder die Datei sich verändert hat.</exception>
    Task<int> InstallierenAsync(string msi, string protokoll, string sha256, CancellationToken ct);
}
