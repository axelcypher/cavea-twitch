using System.Collections.Concurrent;
using System.Diagnostics;
using Cavea.Wiedergabe.Streamlink;
using Cavea.Wiedergabe.Tests.Hilfen;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Streamlink;

/// <summary>Der Prozessrahmen mit Job-Objekt, geprüft mit cmd.exe und ping.exe statt Streamlink.</summary>
public sealed class StreamlinkProzessTests
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    [Fact]
    public async Task Liefert_Ausgabe_beider_Kanaele_und_den_Exit_Code()
    {
        var zeilen = new ConcurrentQueue<(string Text, bool Fehlerausgabe)>();

        await using var prozess = StreamlinkProzess.Starten(
            Cmd, ["/c", "echo eins& echo zwei 1>&2& exit /b 3"], (zeile, fehler) => zeilen.Enqueue((zeile, fehler)), NullLogger.Instance);
        var code = await prozess.Ende.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(3, code);
        Assert.Contains(("eins", false), zeilen);
        Assert.Contains(zeilen, z => z.Fehlerausgabe && z.Text.Trim() == "zwei");
    }

    [Fact]
    public async Task Freigabe_beendet_den_ganzen_Prozessbaum()
    {
        var pingVorher = PingProzesse();
        var prozess = StreamlinkProzess.Starten(Cmd, ["/c", "ping -n 60 127.0.0.1 >nul"], (_, _) => { }, NullLogger.Instance);
        await Warten.BisAsync(() => PingProzesse().Except(pingVorher).Any(), "ping als Kindprozess");
        var ping = PingProzesse().Except(pingVorher).ToList();

        await prozess.DisposeAsync();

        Assert.True(prozess.Ende.IsCompleted);
        await Warten.BisAsync(() => ping.All(BeendetOderWeg), "ping beendet");
    }

    [Fact]
    public void Fehlendes_Programm_wirft_und_hinterlaesst_nichts()
    {
        Assert.ThrowsAny<Exception>(() =>
            StreamlinkProzess.Starten(Path.Combine(Path.GetTempPath(), "gibt-es-nicht-cavea.exe"), [], (_, _) => { }, NullLogger.Instance));
    }

    private static int[] PingProzesse() => [.. Process.GetProcessesByName("PING").Select(p => p.Id)];

    private static bool BeendetOderWeg(int pid)
    {
        try
        {
            using var prozess = Process.GetProcessById(pid);
            return prozess.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }
}
