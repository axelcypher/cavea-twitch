using System.Globalization;
using System.Reflection;
using Cavea.Core.Updates;

namespace Cavea.App.Updates;

/// <summary>
/// Die laufende Version: als SemVer für den Updater, aus der InformationalVersion (die auch Vorabzusätze wie <c>-rc.1</c>
/// trägt, anders als die vierstellige Assembly-Version; ohne Build-Angabe hinter dem <c>+</c>), und die Buildnummer aus dem
/// vierten Feld der Dateiversion (<c>X.Y.Z.N</c>, gesetzt von CI und <c>tools\Baue-Paket.ps1</c>, siehe docs/releasing.md).
/// </summary>
/// <remarks>Der Updater vergleicht nur <see cref="Text"/>; die Buildnummer dient allein der Anzeige.</remarks>
public static class AppVersion
{
    /// <summary>Die Version dieser Cavea als SemVer (<c>X.Y.Z[-rc.N]</c>).</summary>
    public static string Text { get; } = Ermitteln(typeof(AppVersion).Assembly);

    /// <summary>Die Buildnummer; 0 bei einem lokalen Build ohne Nummer.</summary>
    public static int Build { get; } = BuildErmitteln(typeof(AppVersion).Assembly);

    /// <summary>Die Version, wie Cavea sie dem Menschen zeigt: <c>X.Y.Z (build N)</c>, ohne Buildnummer nur <c>X.Y.Z</c>.</summary>
    public static string Anzeige { get; } = Anzeigen(Text, Build);

    /// <summary>Schreibt eine Version mit Buildnummer so, wie Cavea sie zeigt (klein „build“, auch in der deutschen Oberfläche).</summary>
    /// <param name="version">Die SemVer-Version.</param>
    /// <param name="build">Die Buildnummer; 0 oder kleiner heißt „ohne Nummer“.</param>
    public static string Anzeigen(string version, int build) =>
        build > 0 ? string.Create(CultureInfo.InvariantCulture, $"{version} (build {build})") : version;

    internal static string Ermitteln(Assembly assembly)
    {
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var ohneBuild = info?.Split('+', 2)[0];
        if (SemVer.Lesen(ohneBuild) is { } version)
            return version.ToString();
        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }

    internal static int BuildErmitteln(Assembly assembly) =>
        BuildAusDateiversion(assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version);

    /// <summary>Das vierte Feld einer Dateiversion <c>X.Y.Z.N</c>; 0, wenn es fehlt oder ungültig ist.</summary>
    internal static int BuildAusDateiversion(string? dateiversion) =>
        Version.TryParse(dateiversion, out var v) && v.Revision > 0 ? v.Revision : 0;
}
