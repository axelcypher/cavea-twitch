using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Infrastruktur;

/// <summary>
/// Speichert den API-Zugang mit DPAPI (Bereich CurrentUser) verschlüsselt in einer Datei. Geschrieben wird
/// atomar über eine temporäre Datei im selben Ordner, damit ein Absturz nie eine halbe Datei hinterlässt.
/// </summary>
public sealed class DpapiZugangsSpeicher : IZugangsSpeicher, IDisposable
{
    // Zusätzliche Entropie bindet die Daten an diese App und dieses Format.
    private static readonly byte[] Entropie = "Cavea.Zugang.v1"u8.ToArray();

    private readonly string _datei;
    private readonly ILogger<DpapiZugangsSpeicher> _logger;
    private readonly SemaphoreSlim _sperre = new(1, 1);

    /// <param name="datei">Zieldatei, z. B. <see cref="Core.Ablage.CaveaPfade.ZugangsDatei"/>.</param>
    /// <param name="logger">Logger; Tokens werden nie geloggt.</param>
    public DpapiZugangsSpeicher(string datei, ILogger<DpapiZugangsSpeicher> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(datei);
        _datei = datei;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TwitchZugang?> LadenAsync(CancellationToken ct)
    {
        await _sperre.WaitAsync(ct);
        try
        {
            if (!File.Exists(_datei))
                return null;

            var verschluesselt = await File.ReadAllBytesAsync(_datei, ct);
            byte[]? klartext = null;
            try
            {
                klartext = ProtectedData.Unprotect(verschluesselt, Entropie, DataProtectionScope.CurrentUser);
                var daten = JsonSerializer.Deserialize(klartext, ZugangJsonKontext.Default.ZugangsDatei);
                return daten?.AlsZugang();
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException or NotSupportedException)
            {
                // Beschädigt oder von einem anderen Windows-Konto: verwerfen, eine neue Anmeldung ersetzt sie.
                _logger.LogWarning(ex, "Gespeicherter Zugang ist unlesbar und wird verworfen.");
                LoeschenOhneFehler();
                return null;
            }
            finally
            {
                if (klartext is not null)
                    CryptographicOperations.ZeroMemory(klartext);
            }
        }
        finally
        {
            _sperre.Release();
        }
    }

    /// <inheritdoc />
    public async Task SpeichernAsync(TwitchZugang? zugang, CancellationToken ct)
    {
        await _sperre.WaitAsync(ct);
        try
        {
            if (zugang is null)
            {
                if (File.Exists(_datei))
                    File.Delete(_datei);
                _logger.LogInformation("Gespeicherter Zugang gelöscht.");
                return;
            }

            var klartext = JsonSerializer.SerializeToUtf8Bytes(ZugangsDatei.Aus(zugang), ZugangJsonKontext.Default.ZugangsDatei);
            byte[] verschluesselt;
            try
            {
                verschluesselt = ProtectedData.Protect(klartext, Entropie, DataProtectionScope.CurrentUser);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(klartext);
            }

            var ordner = Path.GetDirectoryName(Path.GetFullPath(_datei))!;
            Directory.CreateDirectory(ordner);
            var temporaer = Path.Combine(ordner, $".{Path.GetFileName(_datei)}.{Guid.NewGuid():N}.tmp");
            try
            {
                await using (var strom = new FileStream(temporaer, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    await strom.WriteAsync(verschluesselt, ct);
                    await strom.FlushAsync(ct);
                }

                File.Move(temporaer, _datei, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaer))
                    File.Delete(temporaer);
            }

            _logger.LogInformation("Zugang für {Login} gespeichert.", zugang.Login);
        }
        finally
        {
            _sperre.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _sperre.Dispose();

    private void LoeschenOhneFehler()
    {
        try
        {
            File.Delete(_datei);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Unlesbarer Zugang ließ sich nicht löschen.");
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Unlesbarer Zugang ließ sich nicht löschen.");
        }
    }
}

/// <summary>Speicherformat des Zugangs, getrennt vom Vertragstyp, damit sich beide unabhängig ändern können.</summary>
internal sealed record ZugangsDatei(
    int Version,
    string ZugriffsToken,
    string? AktualisierungsToken,
    DateTimeOffset LaeuftAb,
    IReadOnlyList<string> Berechtigungen,
    string NutzerId,
    string Login,
    string Anzeigename)
{
    /// <summary>Aktuelle Formatversion der gespeicherten Zugangsdaten.</summary>
    public const int AktuelleVersion = 1;

    /// <summary>Erzeugt die Dateidarstellung der Zugangsdaten.</summary>
    public static ZugangsDatei Aus(TwitchZugang z) =>
        new(AktuelleVersion, z.ZugriffsToken, z.AktualisierungsToken, z.LaeuftAb, z.Berechtigungen, z.NutzerId, z.Login, z.Anzeigename);

    /// <summary>Wandelt die Dateidaten in einen Twitch-Zugang um.</summary>
    public TwitchZugang AlsZugang() =>
        new(ZugriffsToken, AktualisierungsToken, LaeuftAb, Berechtigungen ?? [], NutzerId, Login, Anzeigename);

    // Tokens gehören nicht in Logs.
    public override string ToString() => $"ZugangsDatei {{ Version = {Version}, Login = {Login} }}";
}

[JsonSerializable(typeof(ZugangsDatei))]
internal sealed partial class ZugangJsonKontext : JsonSerializerContext;
