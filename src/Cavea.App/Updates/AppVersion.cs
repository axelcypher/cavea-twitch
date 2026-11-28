using System.Reflection;
using Cavea.Core.Updates;

namespace Cavea.App.Updates;

/// <summary>
/// Die laufende Version als SemVer, aus der InformationalVersion (die auch Vorabzusätze wie <c>-rc.1</c> trägt, anders als
/// die vierstellige Assembly-Version); ohne Build-Angabe hinter dem <c>+</c>.
/// </summary>
public static class AppVersion
{
    /// <summary>Die Version dieser Cavea.</summary>
    public static string Text { get; } = Ermitteln(typeof(AppVersion).Assembly);

    internal static string Ermitteln(Assembly assembly)
    {
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var ohneBuild = info?.Split('+', 2)[0];
        if (SemVer.Lesen(ohneBuild) is { } version)
            return version.ToString();
        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
