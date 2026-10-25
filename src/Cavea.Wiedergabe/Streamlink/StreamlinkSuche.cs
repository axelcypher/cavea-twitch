namespace Cavea.Wiedergabe.Streamlink;

/// <summary>Findet das Streamlink-Programm: eingestellter Pfad, sonst PATH, sonst die Standardorte des Installers.</summary>
internal static class StreamlinkSuche
{
    private const string StandardName = "streamlink";
    private const string StandardEndungen = ".COM;.EXE;.BAT;.CMD";

    /// <returns>Vollständiger Pfad zum Programm oder null.</returns>
    public static string? Finden(string? eingestellt) =>
        Finden(
            eingestellt,
            Environment.GetEnvironmentVariable("PATH"),
            Environment.GetEnvironmentVariable("PATHEXT"),
            File.Exists,
            InstallationsOrte());

    /// <summary>Wie <see cref="Finden(string?)"/>, mit austauschbarer Umgebung für Tests.</summary>
    internal static string? Finden(
        string? eingestellt, string? pfadVariable, string? endungsVariable, Func<string, bool> existiert, IEnumerable<string> installationsOrte)
    {
        var name = string.IsNullOrWhiteSpace(eingestellt) ? StandardName : eingestellt.Trim().Trim('"');
        var endungen = Endungen(name, endungsVariable);

        if (Path.IsPathRooted(name) || name.Contains(Path.DirectorySeparatorChar) || name.Contains(Path.AltDirectorySeparatorChar))
            return endungen.Select(endung => Path.GetFullPath(name + endung)).FirstOrDefault(existiert);

        var ordner = (pfadVariable ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(o => o.Trim('"'))
            .Where(o => o.Length > 0 && Path.IsPathFullyQualified(o));
        foreach (var verzeichnis in ordner)
        {
            foreach (var endung in endungen)
            {
                var kandidat = Path.Combine(verzeichnis, name + endung);
                if (existiert(kandidat))
                    return kandidat;
            }
        }

        return IstStandardName(name) ? installationsOrte.FirstOrDefault(existiert) : null;
    }

    private static bool IstStandardName(string name) =>
        string.Equals(name, StandardName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, StandardName + ".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Ohne Endung im Namen alle ausführbaren Endungen aus PATHEXT, sonst nur der Name selbst.</summary>
    private static IReadOnlyList<string> Endungen(string name, string? endungsVariable)
    {
        if (Path.HasExtension(name))
            return [string.Empty];
        return (string.IsNullOrWhiteSpace(endungsVariable) ? StandardEndungen : endungsVariable)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(e => e.StartsWith('.'))
            .Select(e => e.ToLowerInvariant())
            .ToList();
    }

    /// <summary>Wohin der offizielle Windows-Installer von Streamlink installiert.</summary>
    private static IEnumerable<string> InstallationsOrte()
    {
        foreach (var basis in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                 })
        {
            if (!string.IsNullOrEmpty(basis))
                yield return Path.Combine(basis, "Streamlink", "bin", "streamlink.exe");
        }
    }
}
