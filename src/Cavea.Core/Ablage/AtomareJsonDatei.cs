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
/// <typeparam name="T">Gespeicherter Typ; die Serialisierung beschreibt <see cref="JsonTypeInfo{T}"/> (Quellgenerator oder Reflexion).</typeparam>
public sealed class AtomareJsonDatei<T>
    where T : class
{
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
            inhalt = await AtomareDatei.MitWiederholungAsync(() => File.ReadAllBytesAsync(Pfad, ct), Pfad, _logger, ct).ConfigureAwait(false);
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

    /// <summary>Schreibt den Wert atomar über <see cref="AtomareDatei"/>.</summary>
    public async Task SchreibenAsync(T wert, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(wert);
        try
        {
            await AtomareDatei.SchreibenAsync(
                Pfad,
                (strom, token) => JsonSerializer.SerializeAsync(strom, wert, _typInfo, token),
                _logger,
                ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogError(e, "{Datei} ließ sich nicht speichern.", Pfad);
            throw;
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
}
