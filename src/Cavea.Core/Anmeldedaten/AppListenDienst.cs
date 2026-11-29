using System.Security;
using Cavea.Core.Ablage;
using Cavea.Core.Einstellungen;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Anmeldedaten;

/// <summary>
/// Hält Caveas App-Liste (<see cref="CaveaPfade.AppListenDatei"/>) auf dem Stand der Einstellungen: beim Start und nach
/// jeder Änderung der Einstellungen, aber nur, wenn sich der Inhalt ändert; atomar über <see cref="AtomareDatei"/>.
/// Jeder Fehler beim Abgleich wird nur protokolliert, Cavea läuft weiter; die Aufgaben enden nie im Fehlerzustand.
/// </summary>
/// <remarks>Abgleiche laufen nacheinander auf dem Thread-Pool; <see cref="IEinstellungen.Geaendert"/> kann auf jedem Thread kommen.</remarks>
public sealed class AppListenDienst : IDisposable
{
    private readonly IEinstellungen _einstellungen;
    private readonly CaveaPfade _pfade;
    private readonly ILogger<AppListenDienst> _logger;
    private readonly Lock _sperre = new();
    private Task<bool> _kette = Task.FromResult(false);
    private bool _gestartet;
    private bool _freigegeben;

    /// <summary>Verbindet den Dienst mit Einstellungen und Ablageort.</summary>
    public AppListenDienst(IEinstellungen einstellungen, CaveaPfade pfade, ILogger<AppListenDienst> logger)
    {
        ArgumentNullException.ThrowIfNull(einstellungen);
        ArgumentNullException.ThrowIfNull(pfade);
        ArgumentNullException.ThrowIfNull(logger);
        _einstellungen = einstellungen;
        _pfade = pfade;
        _logger = logger;
    }

    /// <summary>Schreibt die Liste einmal und folgt danach jeder Änderung der Einstellungen; ein zweiter Aufruf tut nichts.</summary>
    /// <returns>Der erste Abgleich (true, wenn er die Datei geschrieben hat).</returns>
    public Task<bool> StartenAsync()
    {
        lock (_sperre)
        {
            if (_gestartet || _freigegeben)
                return _kette;
            _gestartet = true;
        }

        _einstellungen.Geaendert += BeiGeaendert;
        return AbgleichenAsync();
    }

    /// <summary>
    /// Schreibt die Liste, wenn sich ihr Inhalt von der Datei unterscheidet. Wirft nicht: Fehler landen im Log.
    /// </summary>
    /// <returns>true, wenn die Datei geschrieben wurde.</returns>
    public Task<bool> AbgleichenAsync()
    {
        lock (_sperre)
        {
            _kette = _kette.ContinueWith(_ => AbgleichenAusfuehrenAsync(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
            return _kette;
        }
    }

    /// <summary>Folgt den Einstellungen nicht mehr; ein laufender Abgleich schreibt noch zu Ende.</summary>
    public void Dispose()
    {
        lock (_sperre)
        {
            if (_freigegeben)
                return;
            _freigegeben = true;
        }

        _einstellungen.Geaendert -= BeiGeaendert;
    }

    private void BeiGeaendert(object? sender, EventArgs e)
    {
        lock (_sperre)
        {
            if (_freigegeben)
                return;
        }

        _ = AbgleichenAsync();
    }

    private async Task<bool> AbgleichenAusfuehrenAsync()
    {
        var datei = _pfade.AppListenDatei;
        try
        {
            var liste = AppListe.FuerCavea(_einstellungen.Aktuell);
            if (AppListe.Pruefen(liste) is { } fehler)
            {
                _logger.LogWarning("Die App-Liste {Datei} wird nicht geschrieben: {Fehler}", datei, fehler);
                return false;
            }

            var inhalt = AppListe.Serialisieren(liste);
            if (inhalt.Length > AppListe.MaxBytes)
            {
                _logger.LogWarning("Die App-Liste {Datei} wäre größer als {Grenze} Bytes und wird nicht geschrieben.", datei, AppListe.MaxBytes);
                return false;
            }

            if (await IstGleichAsync(datei, inhalt).ConfigureAwait(false))
                return false;

            await AtomareDatei.SchreibenAsync(datei, inhalt, _logger, CancellationToken.None).ConfigureAwait(false);
            _logger.LogInformation("App-Liste {Datei} geschrieben: {Eintraege}.", datei, string.Join(", ", liste.Credentials.Select(c => c.Target)));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            _logger.LogWarning(ex, "Die App-Liste {Datei} ließ sich nicht schreiben.", datei);
            return false;
        }
        catch (Exception ex)
        {
            // Auch Unerwartetes (etwa ein ungültiger Pfad bei eigener Ablage) nur protokollieren: Cavea läuft weiter.
            _logger.LogError(ex, "Unerwarteter Fehler beim Abgleich der App-Liste {Datei}.", datei);
            return false;
        }
    }

    private static async Task<bool> IstGleichAsync(string datei, byte[] inhalt)
    {
        var info = new FileInfo(datei);
        if (!info.Exists || info.Length != inhalt.Length)
            return false;
        var vorhanden = await File.ReadAllBytesAsync(datei).ConfigureAwait(false);
        return vorhanden.AsSpan().SequenceEqual(inhalt);
    }
}
