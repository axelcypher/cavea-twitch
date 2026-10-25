using System.Diagnostics;
using System.Windows;
using Cavea.App.Start;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Ablage;

namespace Cavea.App.Tests.Ansichten;

/// <summary>
/// Der WPF-Testthread darf die echte App nicht starten: kein Startablauf mit Fenstern, keine Einzelinstanz-Sperre,
/// kein Log im echten Log-Ordner, keine globale Fehlerbehandlung, die Testausnahmen schluckt.
/// </summary>
[Collection(WpfSammlung.Name)]
public sealed class TestAppTests
{
    [Fact]
    public void Der_Testthread_startet_nicht_die_echte_App()
    {
        var (istEchteApp, fenster, hatRessourcen, sprache) = WpfTestThread.Ausfuehren(() => (
            Application.Current is App,
            Application.Current.Windows.OfType<Window>().Select(f => $"{f.GetType().Name} „{f.Title}“").ToList(),
            Application.Current.TryFindResource("Hintergrund.Flaeche") is not null,
            System.Globalization.CultureInfo.CurrentCulture.Name));

        Assert.False(istEchteApp);
        Assert.True(fenster.Count == 0, $"Offene Fenster: {string.Join(", ", fenster)}");
        Assert.True(hatRessourcen, "Die Ressourcen der App sind geladen.");
        Assert.Equal("de-DE", sprache);
        Assert.DoesNotContain(WpfTestThread.Protokoll, e => e.StartsWith("Application.Exit", StringComparison.Ordinal)
            || e.StartsWith("Dispatcher.ShutdownStarted", StringComparison.Ordinal));
    }

    [Fact]
    public void Ohne_laufende_Cavea_gibt_es_weder_Einzelinstanz_Sperre_noch_neue_Logs()
    {
        WpfTestThread.Abarbeiten();

        // Läuft eine echte Cavea-Instanz, gehören Sperre und Log ihr; dann ist hier nichts zu prüfen.
        if (Process.GetProcessesByName("Cavea").Length > 0)
            return;

        var gesperrt = Mutex.TryOpenExisting(Einzelinstanz.StandardMutexName, out var mutex);
        mutex?.Dispose();
        Assert.False(gesperrt, "Die Tests haben die Einzelinstanz-Sperre der echten App angelegt.");

        var logOrdner = new CaveaPfade().LogOrdner;
        var start = Process.GetCurrentProcess().StartTime.ToUniversalTime();
        var neueLogs = Directory.Exists(logOrdner)
            ? new DirectoryInfo(logOrdner).EnumerateFiles().Where(d => d.LastWriteTimeUtc >= start).Select(d => d.Name).ToList()
            : [];
        Assert.True(neueLogs.Count == 0, $"Die Tests haben in den echten Log-Ordner geschrieben: {string.Join(", ", neueLogs)}");
    }
}
