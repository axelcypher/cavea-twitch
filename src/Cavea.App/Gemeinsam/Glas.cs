using System.Windows;
using Microsoft.Win32;

namespace Cavea.App.Gemeinsam;

/// <summary>Was über den durchscheinenden Fensterhintergrund (Glas) entscheidet.</summary>
/// <param name="Gewuenscht">Einstellung „Durchscheinender Fensterhintergrund“.</param>
/// <param name="WindowsBuild">Build-Nummer von Windows, z. B. 22631.</param>
/// <param name="HoherKontrast">Ob ein Kontrastdesign von Windows aktiv ist.</param>
/// <param name="Transparenzeffekte">Ob „Transparenzeffekte“ in den Windows-Einstellungen an sind.</param>
public readonly record struct GlasLage(bool Gewuenscht, int WindowsBuild, bool HoherKontrast, bool Transparenzeffekte);

/// <summary>
/// Entscheidet ohne Fenster, ob ein Fenster Glas bekommt: Acryl-Systemhintergrund des Desktop Window Managers mit dem
/// Schleier aus <c>Hintergrund.Schleier</c> darüber. Sonst bleibt der Hintergrund deckend (<c>Hintergrund.Fenster</c>).
/// </summary>
/// <remarks>Umgesetzt in <see cref="Fensterrahmen"/>; Begründung und Fallen in <c>docs/design.md</c>.</remarks>
public static class Glas
{
    /// <summary>Erster Build mit <c>DWMWA_SYSTEMBACKDROP_TYPE</c> (Windows 11 22H2).</summary>
    public const int MindestBuild = 22621;

    private static volatile bool _gewuenscht = true;

    /// <summary>Einstellung „Durchscheinender Fensterhintergrund“; der Startablauf setzt sie nach dem Laden der Einstellungen.</summary>
    public static bool Gewuenscht
    {
        get => _gewuenscht;
        set => _gewuenscht = value;
    }

    /// <summary>Ob Glas in dieser Lage möglich und gewünscht ist. Im Vollbild ist das Fenster immer deckend.</summary>
    public static bool Moeglich(GlasLage lage) =>
        lage.Gewuenscht && lage.WindowsBuild >= MindestBuild && !lage.HoherKontrast && lage.Transparenzeffekte;

    /// <summary>Die Lage dieses Rechners.</summary>
    public static GlasLage AktuelleLage() =>
        new(Gewuenscht, OperatingSystem.IsWindows() ? Environment.OSVersion.Version.Build : 0, SystemParameters.HighContrast, TransparenzeffekteAn());

    /// <summary>„Transparenzeffekte“ aus der Registrierung; fehlt der Wert, sind sie an (Standard von Windows).</summary>
    private static bool TransparenzeffekteAn()
    {
        try
        {
            using var schluessel = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return schluessel?.GetValue("EnableTransparency") is not int wert || wert != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return true;
        }
    }
}
