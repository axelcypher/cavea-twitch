namespace Cavea.App.Infrastruktur;

/// <summary>Ablageorte der App zur Laufzeit (siehe docs/architektur.md).</summary>
public sealed class AppPfade
{
    /// <param name="roaming">Ordner für Einstellungen und Zugang, üblicherweise <c>%APPDATA%\Cavea</c>.</param>
    /// <param name="lokal">Ordner für Logs und Cache, üblicherweise <c>%LOCALAPPDATA%\Cavea</c>.</param>
    public AppPfade(string roaming, string lokal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roaming);
        ArgumentException.ThrowIfNullOrWhiteSpace(lokal);
        Roaming = roaming;
        Lokal = lokal;
    }

    /// <summary>Pfade unter <c>%APPDATA%</c> und <c>%LOCALAPPDATA%</c> des angemeldeten Windows-Nutzers.</summary>
    public static AppPfade Standard() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cavea"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cavea"));

    /// <summary><c>%APPDATA%\Cavea</c>.</summary>
    public string Roaming { get; }

    /// <summary><c>%LOCALAPPDATA%\Cavea</c>.</summary>
    public string Lokal { get; }

    /// <summary>DPAPI-verschlüsselter API-Zugang.</summary>
    public string ZugangDatei => Path.Combine(Roaming, "zugang.bin");

    /// <summary>Tägliche Logdateien.</summary>
    public string LogOrdner => Path.Combine(Lokal, "logs");

    /// <summary>Platten-Cache für Emotes und Badges.</summary>
    public string BildCacheOrdner => Path.Combine(Lokal, "cache");
}
