using System.Security.Cryptography;
using System.Text;
using Cavea.Core.Ablage;
using Cavea.Core.Yamtrack;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Infrastruktur;

/// <summary>
/// Speichert das Yamtrack-Token mit DPAPI (Bereich CurrentUser) verschlüsselt, wie <see cref="DpapiZugangsSpeicher"/>
/// den Twitch-Zugang. Geschrieben wird über <see cref="AtomareDatei"/>; das Token erscheint nie im Log.
/// </summary>
public sealed class DpapiYamtrackTokenSpeicher : IYamtrackTokenSpeicher, IDisposable
{
    // Eigene Entropie, damit sich Zugang und Yamtrack-Token nicht gegenseitig entschlüsseln lassen.
    private static readonly byte[] Entropie = "Cavea.Yamtrack.v1"u8.ToArray();

    private readonly string _datei;
    private readonly ILogger<DpapiYamtrackTokenSpeicher> _logger;
    private readonly SemaphoreSlim _sperre = new(1, 1);

    /// <param name="datei">Zieldatei, z. B. <see cref="CaveaPfade.YamtrackTokenDatei"/>.</param>
    /// <param name="logger">Logger; das Token wird nie geloggt.</param>
    public DpapiYamtrackTokenSpeicher(string datei, ILogger<DpapiYamtrackTokenSpeicher> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(datei);
        _datei = datei;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<string?> LadenAsync(CancellationToken ct)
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
                var token = Encoding.UTF8.GetString(klartext);
                return string.IsNullOrWhiteSpace(token) ? null : token;
            }
            catch (CryptographicException ex)
            {
                // Beschädigt oder von einem anderen Windows-Konto: verwerfen, der Nutzer trägt das Token neu ein.
                _logger.LogWarning(ex, "Gespeichertes Yamtrack-Token ist unlesbar und wird verworfen.");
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
    public async Task SpeichernAsync(string? token, CancellationToken ct)
    {
        await _sperre.WaitAsync(ct);
        try
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                if (File.Exists(_datei))
                    File.Delete(_datei);
                return;
            }

            var klartext = Encoding.UTF8.GetBytes(token.Trim());
            byte[] verschluesselt;
            try
            {
                verschluesselt = ProtectedData.Protect(klartext, Entropie, DataProtectionScope.CurrentUser);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(klartext);
            }

            await AtomareDatei.SchreibenAsync(_datei, verschluesselt, _logger, ct);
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Unlesbares Yamtrack-Token ließ sich nicht löschen.");
        }
    }
}
