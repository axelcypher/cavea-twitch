using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Ablage;

/// <summary>
/// Eine JSON-Datei, die atomar geschrieben wird: erst vollständig in eine temporäre Datei daneben, dann ersetzt sie
/// das Original. Eine beschädigte Datei wird beim Lesen als <c>*.defekt-&lt;zeit&gt;</c> beiseitegelegt.
/// </summary>
/// <remarks>Nicht threadsicher; Aufrufer serialisieren die Zugriffe auf dieselbe Datei.</remarks>
/// <typeparam name="T">Gespeicherter Typ; die Serialisierung kommt aus <see cref="JsonTypeInfo{T}"/> (Quellgenerator).</typeparam>
public sealed class AtomareJsonDatei<T>
    where T : class
{
    // Virenscanner und Indexdienste sperren frisch geschriebene Dateien unter Windows gern kurz.
    private const int Versuche = 3;
    private static readonly TimeSpan Wartezeit = TimeSpan.FromMilliseconds(150);

    private readonly JsonTypeInfo<T> _typInfo;
    private readonly ILogger _logger;
    private readonly TimeProvider _zeit;

    public AtomareJsonDatei(string pfad, JsonTypeInfo<T> typInfo, ILogger logger, TimeProvider zeit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pfad);
        ArgumentNullException.ThrowIfNull(typInfo);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(zeit);
        Pfad = Path.GetFullPath(pfad);
        _typInfo = typInfo;
        _logger = logger;
        _zeit = zeit;
    }

    public string Pfad { get; }

    /// <summary>Liest die Datei.</summary>
    /// <returns>Den gespeicherten Wert oder null, wenn die Datei fehlt oder beschädigt war (sie liegt dann als Sicherung daneben).</returns>
    /// <exception cref="IOException">Wenn die Datei existiert, aber nicht lesbar ist; sie bleibt dann unangetastet.</exception>
    public async Task<T?> LesenAsync(CancellationToken ct)
    {
        byte[] inhalt;
        try
        {
            inhalt = await MitWiederholungAsync(() => File.ReadAllBytesAsync(Pfad, ct), ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(e, "{Datei} ließ sich nicht lesen.", Pfad);
            throw;
        }

        try
        {
            var wert = JsonSerializer.Deserialize(inhalt, _typInfo);
            if (wert is not null)
                return wert;
            _logger.LogWarning("{Datei} enthält keinen Wert und wird beiseitegelegt.", Pfad);
        }
        catch (JsonException e)
        {
            _logger.LogWarning(e, "{Datei} ist beschädigt und wird beiseitegelegt.", Pfad);
        }

        Beiseitelegen();
        return null;
    }

    /// <summary>Schreibt den Wert vollständig in eine temporäre Datei und ersetzt dann das Original.</summary>
    public async Task SchreibenAsync(T wert, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(wert);
        var ordner = Path.GetDirectoryName(Pfad)!;
        var temporaer = Path.Combine(ordner, $"{Path.GetFileName(Pfad)}.{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(ordner);
            var strom = new FileStream(temporaer, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
            await using (strom.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(strom, wert, _typInfo, ct).ConfigureAwait(false);
                await strom.FlushAsync(ct).ConfigureAwait(false);
                strom.Flush(flushToDisk: true);
            }

            await MitWiederholungAsync(
                () =>
                {
                    File.Move(temporaer, Pfad, overwrite: true);
                    return Task.FromResult(true);
                },
                ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogError(e, "{Datei} ließ sich nicht speichern.", Pfad);
            throw;
        }
        finally
        {
            TemporaereDateiLoeschen(temporaer);
        }
    }

    private void Beiseitelegen()
    {
        var zeitstempel = _zeit.GetLocalNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var ziel = $"{Pfad}.defekt-{zeitstempel}";
        for (var nummer = 2; File.Exists(ziel); nummer++)
            ziel = $"{Pfad}.defekt-{zeitstempel}-{nummer}";

        try
        {
            File.Move(Pfad, ziel);
            _logger.LogWarning("Beschädigte Datei gesichert als {Sicherung}; es gelten Standardwerte.", ziel);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(e, "{Datei} ließ sich nicht beiseitelegen; es gelten Standardwerte.", Pfad);
        }
    }

    private void TemporaereDateiLoeschen(string temporaer)
    {
        try
        {
            if (File.Exists(temporaer))
                File.Delete(temporaer);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(e, "Temporäre Datei {Datei} ließ sich nicht löschen.", temporaer);
        }
    }

    private async Task<TErgebnis> MitWiederholungAsync<TErgebnis>(Func<Task<TErgebnis>> aktion, CancellationToken ct)
    {
        for (var versuch = 1; ; versuch++)
        {
            try
            {
                return await aktion().ConfigureAwait(false);
            }
            catch (IOException e) when (versuch < Versuche && e is not (FileNotFoundException or DirectoryNotFoundException or PathTooLongException))
            {
                _logger.LogDebug(e, "Zugriff auf {Datei} gescheitert (Versuch {Versuch}), neuer Versuch.", Pfad, versuch);
                await Task.Delay(Wartezeit, ct).ConfigureAwait(false);
            }
        }
    }
}
