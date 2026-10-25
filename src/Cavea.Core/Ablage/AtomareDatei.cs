using Microsoft.Extensions.Logging;

namespace Cavea.Core.Ablage;

/// <summary>
/// Einziger Weg, Dateien atomar zu schreiben: erst vollständig in eine temporäre Datei daneben, auf die Platte
/// geflusht, dann per Umbenennen ersetzt. Ein Absturz hinterlässt also entweder die alte oder die neue Datei.
/// </summary>
/// <remarks>Nicht threadsicher je Zieldatei; Aufrufer serialisieren Zugriffe auf dieselbe Datei.</remarks>
public static class AtomareDatei
{
    // Virenscanner und Indexdienste sperren frisch geschriebene Dateien unter Windows gern kurz.
    private const int Versuche = 3;
    private static readonly TimeSpan Wartezeit = TimeSpan.FromMilliseconds(150);

    /// <summary>Schreibt <paramref name="inhalt"/> atomar nach <paramref name="pfad"/>.</summary>
    public static Task SchreibenAsync(string pfad, ReadOnlyMemory<byte> inhalt, ILogger logger, CancellationToken ct) =>
        SchreibenAsync(pfad, (strom, token) => strom.WriteAsync(inhalt, token).AsTask(), logger, ct);

    /// <summary>Schreibt atomar nach <paramref name="pfad"/>; <paramref name="schreiben"/> füllt den Strom der temporären Datei.</summary>
    /// <exception cref="IOException">Wenn Schreiben oder Ersetzen auch nach Wiederholungen scheitert.</exception>
    public static async Task SchreibenAsync(string pfad, Func<Stream, CancellationToken, Task> schreiben, ILogger logger, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pfad);
        ArgumentNullException.ThrowIfNull(schreiben);
        ArgumentNullException.ThrowIfNull(logger);

        var ziel = Path.GetFullPath(pfad);
        var ordner = Path.GetDirectoryName(ziel)!;
        var temporaer = Path.Combine(ordner, $"{Path.GetFileName(ziel)}.{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(ordner);
            var strom = new FileStream(temporaer, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
            await using (strom.ConfigureAwait(false))
            {
                await schreiben(strom, ct).ConfigureAwait(false);
                await strom.FlushAsync(ct).ConfigureAwait(false);
                strom.Flush(flushToDisk: true);
            }

            await MitWiederholungAsync(
                () =>
                {
                    File.Move(temporaer, ziel, overwrite: true);
                    return Task.FromResult(true);
                },
                ziel,
                logger,
                ct).ConfigureAwait(false);
        }
        finally
        {
            TemporaereDateiLoeschen(temporaer, logger);
        }
    }

    /// <summary>
    /// Führt einen Dateizugriff aus und wiederholt ihn bei vorübergehenden Sperren (IOException außer „nicht gefunden“)
    /// bis zu dreimal mit kurzer Pause.
    /// </summary>
    public static async Task<T> MitWiederholungAsync<T>(Func<Task<T>> aktion, string pfad, ILogger logger, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(aktion);
        ArgumentNullException.ThrowIfNull(logger);
        for (var versuch = 1; ; versuch++)
        {
            try
            {
                return await aktion().ConfigureAwait(false);
            }
            catch (IOException e) when (versuch < Versuche && e is not (FileNotFoundException or DirectoryNotFoundException or PathTooLongException))
            {
                logger.LogDebug(e, "Zugriff auf {Datei} gescheitert (Versuch {Versuch}), neuer Versuch.", pfad, versuch);
                await Task.Delay(Wartezeit, ct).ConfigureAwait(false);
            }
        }
    }

    private static void TemporaereDateiLoeschen(string temporaer, ILogger logger)
    {
        try
        {
            if (File.Exists(temporaer))
                File.Delete(temporaer);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(e, "Temporäre Datei {Datei} ließ sich nicht löschen.", temporaer);
        }
    }
}
