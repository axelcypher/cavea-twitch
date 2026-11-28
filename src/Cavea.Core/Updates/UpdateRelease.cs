namespace Cavea.Core.Updates;

/// <summary>Ein Release, das neuer ist als die laufende Version, mit den Dateien, die Cavea für das Update braucht.</summary>
public sealed record UpdateRelease
{
    /// <summary>Die Version (<c>0.3.0</c>).</summary>
    public string Version { get; init; } = string.Empty;

    /// <summary>Das Tag (<c>v0.3.0</c>).</summary>
    public string Tag { get; init; } = string.Empty;

    /// <summary>Der Titel des Releases.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Die Release-Notes (Markdown, auf <see cref="UpdateQuelle.MaxNotizen"/> gekürzt).</summary>
    public string Notizen { get; init; } = string.Empty;

    /// <summary>Die Webseite des Releases.</summary>
    public string Seite { get; init; } = string.Empty;

    /// <summary>Wann GitHub es veröffentlicht hat (ISO 8601).</summary>
    public string? VeroeffentlichtAm { get; init; }

    /// <summary>Ob es eine Vorabversion ist (GitHub-Kennzeichen oder Versionszusatz).</summary>
    public bool Vorabversion { get; init; }

    /// <summary>Der Dateiname des Installers.</summary>
    public string Installer { get; init; } = string.Empty;

    /// <summary>Die API-Adresse des Installers (<c>…/releases/assets/&lt;id&gt;</c>).</summary>
    public string InstallerAdresse { get; init; } = string.Empty;

    /// <summary>Seine Größe in Bytes laut GitHub.</summary>
    public long InstallerGroesse { get; init; }

    /// <summary>Die API-Adresse von <see cref="UpdateQuelle.Pruefsummendatei"/>.</summary>
    public string PruefsummenAdresse { get; init; } = string.Empty;

    /// <summary>
    /// Ob das Release genau das nennt, was <see cref="ReleaseAuswahl.Waehlen"/> annimmt: eine normalisierte Version, ihr
    /// Tag <c>v&lt;version&gt;</c>, den Installer <see cref="UpdateQuelle.InstallerName"/>, beide Dateien als Assets dieses
    /// Repositorys und eine Seite des Repositorys. Ein aus <c>update.json</c> gelesenes Release (die Datei kann jedes
    /// Programm des Nutzers schreiben) wird nur dann verwendet.
    /// </summary>
    public bool IstEcht() =>
        SemVer.Lesen(Version) is { } v && v.ToString() == Version
        && Tag == "v" + Version
        && Installer == UpdateQuelle.InstallerName(Version)
        && UpdateQuelle.IstAssetAdresse(InstallerAdresse)
        && UpdateQuelle.IstAssetAdresse(PruefsummenAdresse)
        && InstallerAdresse != PruefsummenAdresse
        && InstallerGroesse >= 0
        && UpdateQuelle.IstReleaseSeite(Seite);
}
