namespace Cavea.Core.Ablage;

/// <summary>
/// Ablageorte der App zur Laufzeit: Daten (Einstellungen, Kanalliste, Zugang) unter <c>%APPDATA%\Cavea</c>,
/// rechnerlokale Daten (WebView2-Profil, Logs, Bild-Cache) unter <c>%LOCALAPPDATA%\Cavea</c>, die App-Liste der
/// Zugangsdaten unter <c>%LOCALAPPDATA%\Latinum\credentials</c>.
/// </summary>
/// <remarks>Legt keine Ordner an; das übernehmen die Dienste beim ersten Schreiben.</remarks>
public sealed class CaveaPfade
{
    private const string AppOrdner = "Cavea";

    /// <summary>Die Standardorte unter <c>%APPDATA%</c> und <c>%LOCALAPPDATA%</c>.</summary>
    public CaveaPfade()
        : this(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), AppOrdner),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), AppOrdner),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Latinum", "credentials"))
    {
    }

    /// <summary>Eigene Basisordner, etwa für Tests oder eine portable Installation.</summary>
    /// <param name="datenOrdner">Ersetzt <c>%APPDATA%\Cavea</c>.</param>
    /// <param name="lokalerOrdner">Ersetzt <c>%LOCALAPPDATA%\Cavea</c>.</param>
    /// <param name="appListenOrdner">
    /// Ersetzt <c>%LOCALAPPDATA%\Latinum\credentials</c>; ohne Angabe <c>credentials</c> unter <paramref name="lokalerOrdner"/>,
    /// damit Tests nie die echte App-Liste anfassen.
    /// </param>
    public CaveaPfade(string datenOrdner, string lokalerOrdner, string? appListenOrdner = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(datenOrdner);
        ArgumentException.ThrowIfNullOrWhiteSpace(lokalerOrdner);
        DatenOrdner = Path.GetFullPath(datenOrdner);
        LokalerOrdner = Path.GetFullPath(lokalerOrdner);
        AppListenOrdner = Path.GetFullPath(string.IsNullOrWhiteSpace(appListenOrdner) ? Path.Combine(lokalerOrdner, "credentials") : appListenOrdner);
    }

    /// <summary>Basisordner für dauerhafte Daten, standardmäßig <c>%APPDATA%\Cavea</c>.</summary>
    public string DatenOrdner { get; }

    /// <summary>Basisordner für rechnerlokale Daten, standardmäßig <c>%LOCALAPPDATA%\Cavea</c>.</summary>
    public string LokalerOrdner { get; }

    /// <summary>
    /// Gemeinsamer Ordner der App-Listen aller Latinum-Apps, standardmäßig <c>%LOCALAPPDATA%\Latinum\credentials</c>;
    /// Castellan liest ihn und füllt den Windows-Tresor.
    /// </summary>
    public string AppListenOrdner { get; }

    /// <summary>Caveas App-Liste: welche Einträge im Windows-Tresor Cavea gerade liest.</summary>
    public string AppListenDatei => Path.Combine(AppListenOrdner, "cavea.json");

    public string EinstellungsDatei => Path.Combine(DatenOrdner, "einstellungen.json");

    public string KanallistenDatei => Path.Combine(DatenOrdner, "kanalliste.json");

    /// <summary>DPAPI-verschlüsselter Zugang zur Twitch-API.</summary>
    public string ZugangsDatei => Path.Combine(DatenOrdner, "zugang.bin");

    /// <summary>DPAPI-verschlüsseltes Token für Yamtrack.</summary>
    public string YamtrackTokenDatei => Path.Combine(DatenOrdner, "yamtrack.bin");

    /// <summary>Noch nicht an Yamtrack gesendete Watchtime-Berichte.</summary>
    public string YamtrackWarteschlangeDatei => Path.Combine(DatenOrdner, "yamtrack-warteschlange.json");

    /// <summary>Gemeinsames WebView2-Profil (Cookies, Cache) der Schattenplayer und der Web-Anmeldung.</summary>
    public string WebView2Ordner => Path.Combine(LokalerOrdner, "WebView2");

    public string LogOrdner => Path.Combine(LokalerOrdner, "logs");

    /// <summary>Bild-Cache für Emotes und Badges.</summary>
    public string CacheOrdner => Path.Combine(LokalerOrdner, "cache");

    /// <summary>Was der Updater zwischen zwei Starts behält (gefundenes Release, ETag); rechnerlokal wie der Installer.</summary>
    public string UpdateZustandsDatei => Path.Combine(LokalerOrdner, "update.json");

    /// <summary>Geladener Installer und sein Protokoll; das nächste Update ersetzt beide.</summary>
    public string UpdateOrdner => Path.Combine(LokalerOrdner, "updates");
}
