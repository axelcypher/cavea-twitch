using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Cavea.Wiedergabe.Streamlink;

/// <summary>
/// Ein Streamlink-Prozess an einem eigenen <see cref="JobObjekt"/>; liefert Standardausgabe und -fehler zeilenweise.
/// Die Freigabe beendet den ganzen Prozessbaum (streamlink.exe startet Python als Kindprozess).
/// </summary>
internal sealed class StreamlinkProzess : IAsyncDisposable
{
    private static readonly TimeSpan Beendefrist = TimeSpan.FromSeconds(5);

    private readonly Process _prozess;
    private readonly JobObjekt? _job;
    private readonly bool _imJob;
    private readonly ILogger _logger;
    private int _freigegeben;

    private StreamlinkProzess(Process prozess, JobObjekt? job, bool imJob, ILogger logger)
    {
        _prozess = prozess;
        _job = job;
        _imJob = imJob;
        _logger = logger;
        Ende = EndeAbwartenAsync();
    }

    public int Kennung => _prozess.Id;

    /// <summary>Exit-Code, sobald der Prozess beendet und seine Ausgabe vollständig gelesen ist.</summary>
    public Task<int> Ende { get; }

    /// <param name="zeile">Bekommt jede Zeile; der zweite Wert ist true für die Standardfehlerausgabe. Kann gleichzeitig von zwei Threads kommen.</param>
    /// <exception cref="Win32Exception">Wenn sich das Programm nicht starten lässt.</exception>
    public static StreamlinkProzess Starten(string programm, IReadOnlyList<string> argumente, Action<string, bool> zeile, ILogger logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(programm);
        ArgumentNullException.ThrowIfNull(argumente);
        ArgumentNullException.ThrowIfNull(zeile);

        var start = new ProcessStartInfo(programm)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in argumente)
            start.ArgumentList.Add(argument);

        // Python puffert Ausgaben in eine Pipe sonst blockweise; die Bereitschaftszeile käme verspätet.
        start.Environment["PYTHONUNBUFFERED"] = "1";
        start.Environment["PYTHONIOENCODING"] = "utf-8";

        var job = JobAnlegen(logger);
        var prozess = new Process { StartInfo = start };
        prozess.OutputDataReceived += (_, e) => Weitergeben(e.Data, fehlerausgabe: false);
        prozess.ErrorDataReceived += (_, e) => Weitergeben(e.Data, fehlerausgabe: true);
        try
        {
            prozess.Start();
        }
        catch
        {
            prozess.Dispose();
            job?.Dispose();
            throw;
        }

        // Kindprozesse, die nach der Zuweisung entstehen, gehören automatisch zum Job.
        var imJob = job?.Zuweisen(prozess) ?? false;
        if (job is not null && !imJob)
            logger.LogWarning("Streamlink (PID {Pid}) ließ sich nicht an das Job-Objekt hängen; beim Beenden wird der Prozessbaum einzeln beendet.", prozess.Id);

        prozess.StandardInput.Close();
        prozess.BeginOutputReadLine();
        prozess.BeginErrorReadLine();
        return new StreamlinkProzess(prozess, job, imJob, logger);

        void Weitergeben(string? text, bool fehlerausgabe)
        {
            if (text is null)
                return;
            try
            {
                zeile(text, fehlerausgabe);
            }
            catch (Exception e)
            {
                logger.LogError(e, "Eine Streamlink-Ausgabezeile ließ sich nicht verarbeiten.");
            }
        }
    }

    /// <summary>Beendet den Prozessbaum und wartet kurz auf das Ende.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _freigegeben, 1) != 0)
            return;

        if (_imJob)
            _job!.Dispose();
        else
            ProzessbaumBeenden();

        if (!await BeendetInnerhalbAsync().ConfigureAwait(false))
        {
            ProzessbaumBeenden();
            if (!await BeendetInnerhalbAsync().ConfigureAwait(false))
                _logger.LogError("Streamlink (PID {Pid}) ließ sich nicht beenden.", _prozess.Id);
        }

        _job?.Dispose();
        _prozess.Dispose();
    }

    private async Task<int> EndeAbwartenAsync()
    {
        await _prozess.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        return _prozess.ExitCode;
    }

    private async Task<bool> BeendetInnerhalbAsync()
    {
        try
        {
            await Ende.WaitAsync(Beendefrist).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private void ProzessbaumBeenden()
    {
        try
        {
            _prozess.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            _logger.LogDebug(e, "Streamlink-Prozessbaum (PID {Pid}) war schon beendet.", _prozess.Id);
        }
    }

    private static JobObjekt? JobAnlegen(ILogger logger)
    {
        try
        {
            return JobObjekt.Erzeugen();
        }
        catch (Win32Exception e)
        {
            logger.LogWarning(e, "Ohne Job-Objekt überlebt Streamlink einen Absturz von Cavea.");
            return null;
        }
    }
}
