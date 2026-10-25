using Cavea.Core.Ablage;

namespace Cavea.Core.Tests.Ablage;

/// <summary>Eigene, leere Ablageordner je Test; werden beim Dispose gelöscht.</summary>
internal sealed class TestAblage : IDisposable
{
    public TestAblage()
    {
        Wurzel = Path.Combine(Path.GetTempPath(), "cavea-tests", Guid.NewGuid().ToString("N"));
        Pfade = new CaveaPfade(Path.Combine(Wurzel, "daten"), Path.Combine(Wurzel, "lokal"));
    }

    public string Wurzel { get; }

    public CaveaPfade Pfade { get; }

    /// <summary>Alle Dateien im Datenordner (Name ohne Pfad).</summary>
    public IReadOnlyList<string> DatenDateien() =>
        Directory.Exists(Pfade.DatenOrdner)
            ? Directory.GetFiles(Pfade.DatenOrdner).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToList()
            : [];

    public void Dispose()
    {
        try
        {
            Directory.Delete(Wurzel, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }
}
