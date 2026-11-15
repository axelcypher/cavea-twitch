using Microsoft.Win32;

namespace Cavea.App.Infrastruktur;

/// <summary>Ob Cavea nach der Anmeldung bei Windows startet.</summary>
public interface IWindowsStart
{
    /// <summary>Ob der Start mit Windows eingerichtet ist.</summary>
    bool IstEingerichtet { get; }

    /// <summary>Richtet den Start mit Windows für die laufende Cavea.exe ein bzw. entfernt ihn.</summary>
    /// <exception cref="UnauthorizedAccessException">Der Schlüssel ist gesperrt, etwa durch eine Richtlinie.</exception>
    /// <exception cref="System.Security.SecurityException">Fehlende Rechte am Schlüssel.</exception>
    void Einrichten(bool an);
}

/// <summary>
/// Start mit Windows über den Run-Schlüssel des angemeldeten Nutzers
/// (<c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>), Wert „Cavea“ mit dem Pfad der laufenden Cavea.exe.
/// Gilt nur für dieses Windows-Konto und braucht keine Administratorrechte; die Startseite des Task-Managers zeigt
/// und schaltet denselben Eintrag.
/// </summary>
/// <remarks>Liegt Cavea inzwischen woanders, schreibt das nächste Einrichten den neuen Pfad.</remarks>
public sealed class RegistryWindowsStart : IWindowsStart
{
    /// <summary>Run-Schlüssel unter <see cref="Registry.CurrentUser"/>.</summary>
    public const string RunSchluessel = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Name des Werts im Run-Schlüssel.</summary>
    public const string WertName = "Cavea";

    private readonly RegistryKey _wurzel;
    private readonly string _schluessel;
    private readonly string _programm;

    /// <summary>Für die laufende Cavea.exe im Run-Schlüssel des angemeldeten Nutzers.</summary>
    public RegistryWindowsStart()
        : this(Registry.CurrentUser, RunSchluessel, Environment.ProcessPath ?? throw new InvalidOperationException("Der Pfad von Cavea.exe ist unbekannt."))
    {
    }

    /// <param name="wurzel">Registrierungszweig, etwa <see cref="Registry.CurrentUser"/>.</param>
    /// <param name="schluessel">Unterschlüssel für den Eintrag.</param>
    /// <param name="programm">Pfad der ausführbaren Datei.</param>
    internal RegistryWindowsStart(RegistryKey wurzel, string schluessel, string programm)
    {
        _wurzel = wurzel;
        _schluessel = schluessel;
        _programm = programm;
    }

    /// <inheritdoc />
    public bool IstEingerichtet
    {
        get
        {
            using var schluessel = _wurzel.OpenSubKey(_schluessel);
            return schluessel?.GetValue(WertName) is string befehl && !string.IsNullOrWhiteSpace(befehl);
        }
    }

    /// <inheritdoc />
    public void Einrichten(bool an)
    {
        if (an)
        {
            using var schluessel = _wurzel.CreateSubKey(_schluessel, writable: true);
            schluessel.SetValue(WertName, $"\"{_programm}\"", RegistryValueKind.String);
            return;
        }

        using var vorhanden = _wurzel.OpenSubKey(_schluessel, writable: true);
        vorhanden?.DeleteValue(WertName, throwOnMissingValue: false);
    }
}
