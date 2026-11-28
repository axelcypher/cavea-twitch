using System.Globalization;

namespace Cavea.Core.Updates;

/// <summary>
/// Woher die Updates kommen und welche Grenzen gelten: die Releases von <see cref="Repository"/> auf GitHub, ihr
/// Installer <see cref="InstallerName"/> und die Prüfsummendatei <see cref="Pruefsummendatei"/>.
/// </summary>
public static class UpdateQuelle
{
    /// <summary>Das GitHub-Repository der Releases.</summary>
    public const string Repository = "axelcypher/cavea-twitch";

    /// <summary>Liste der Releases über die GitHub-API (neueste zuerst).</summary>
    public const string ReleasesApi = "https://api.github.com/repos/" + Repository + "/releases?per_page=30";

    /// <summary>Die Webseite der Releases (zum Herunterladen von Hand).</summary>
    public const string ReleaseSeite = "https://github.com/" + Repository + "/releases";

    /// <summary>So beginnt die Seite eines einzelnen Releases.</summary>
    public const string ReleaseSeitePraefix = ReleaseSeite + "/";

    /// <summary>So beginnt die Download-Adresse jeder Datei eines Releases (<c>browser_download_url</c>).</summary>
    public const string DownloadPraefix = ReleaseSeite + "/download/";

    /// <summary>So beginnt die API-Adresse eines Assets (<c>url</c>); dahinter steht nur noch seine Nummer.</summary>
    public const string AssetApiPraefix = "https://api.github.com/repos/" + Repository + "/releases/assets/";

    /// <summary>Der Host, an den allein das Token geht.</summary>
    public const string ApiHost = "api.github.com";

    /// <summary>Die Prüfsummendatei eines Releases (Format von <c>sha256sum</c>).</summary>
    public const string Pruefsummendatei = "SHA256SUMS.txt";

    /// <summary>
    /// Generischer Eintrag der Windows-Anmeldeinformationsverwaltung mit dem Token für die privaten Repos, gemeinsam für
    /// alle Latinum-Apps. Das Kennwort ist das Token.
    /// </summary>
    public const string TokenZiel = "latinum/github/releases";

    /// <summary>Kürzester erlaubter Abstand der Prüfungen in Stunden.</summary>
    public const int MinIntervallStunden = 1;

    /// <summary>Längster erlaubter Abstand der Prüfungen in Stunden (30 Tage).</summary>
    public const int MaxIntervallStunden = 720;

    /// <summary>Größte angenommene Antwort der Release-Liste.</summary>
    public const long MaxApiGroesse = 4 * 1024 * 1024;

    /// <summary>Größte angenommene Prüfsummendatei.</summary>
    public const long MaxPruefsummenGroesse = 64 * 1024;

    /// <summary>Größter angenommener Installer.</summary>
    public const long MaxInstallerGroesse = 1024L * 1024 * 1024;

    /// <summary>Längere Release-Notes werden gekürzt (in Zeichen; der Dialog zeigt sie).</summary>
    public const int MaxNotizen = 8 * 1024;

    /// <summary>Speicher-Hosts, auf die GitHub den Asset-Abruf umleitet; nur dorthin folgt Cavea, ohne Token.</summary>
    public static IReadOnlyList<string> SpeicherHosts { get; } =
        ["objects.githubusercontent.com", "release-assets.githubusercontent.com", "github-releases.githubusercontent.com"];

    /// <summary>Der Installer einer Version (<c>Cavea-0.3.0-win-x64.msi</c>).</summary>
    public static string InstallerName(string version) => $"Cavea-{version}-win-x64.msi";

    /// <summary>Die Download-Adresse der Datei <paramref name="datei"/> des Releases mit dem Tag <paramref name="tag"/>.</summary>
    public static string DownloadAdresse(string tag, string datei) => DownloadPraefix + tag + "/" + datei;

    /// <summary>Ob <paramref name="adresse"/> genau die API-Adresse eines Assets dieses Repositorys ist.</summary>
    public static bool IstAssetAdresse(string? adresse) =>
        adresse is not null
        && adresse.StartsWith(AssetApiPraefix, StringComparison.Ordinal)
        && adresse.Length > AssetApiPraefix.Length
        && adresse.Length - AssetApiPraefix.Length <= 20
        && adresse.AsSpan(AssetApiPraefix.Length).IndexOfAnyExceptInRange('0', '9') < 0;

    /// <summary>Ob die Umleitung des Asset-Abrufs auf einen erlaubten Speicher-Host per HTTPS zeigt.</summary>
    public static bool IstErlaubteUmleitung(Uri? ziel) =>
        ziel is { IsAbsoluteUri: true }
        && ziel.Scheme == Uri.UriSchemeHttps
        && ziel.IsDefaultPort
        && string.IsNullOrEmpty(ziel.UserInfo)
        && SpeicherHosts.Contains(ziel.IdnHost, StringComparer.OrdinalIgnoreCase);

    /// <summary>Ob die Seite eine Release-Seite dieses Repositorys ohne Leerzeichen oder Anführungszeichen ist.</summary>
    public static bool IstReleaseSeite(string? seite) =>
        seite is not null
        && (seite == ReleaseSeite || seite.StartsWith(ReleaseSeitePraefix, StringComparison.Ordinal))
        && !seite.Any(z => char.IsWhiteSpace(z) || z == '"');

    /// <summary>Der Abstand der Prüfungen, auf den erlaubten Bereich beschnitten.</summary>
    public static TimeSpan Intervall(int stunden) =>
        TimeSpan.FromHours(Math.Clamp(stunden, MinIntervallStunden, MaxIntervallStunden));

    /// <summary>MiB mit einer Nachkommastelle, für Fortschrittsanzeigen.</summary>
    public static string MiB(long bytes) => (bytes / 1_048_576.0).ToString("0.0", CultureInfo.GetCultureInfo("de-DE"));
}
