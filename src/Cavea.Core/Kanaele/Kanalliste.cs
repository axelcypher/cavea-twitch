using System.Collections.Immutable;
using Cavea.Core.Ablage;
using Cavea.Core.Gemeinsam;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Kanaele;

/// <summary>
/// Die gespeicherte Kanalliste in Rangfolge samt Autostart je Kanal, abgelegt als <see cref="CaveaPfade.KanallistenDatei"/>.
/// Jeder Kanal (nach <see cref="Kanal.Id"/>) kommt höchstens einmal vor; Autostart haben nur Kanäle der Liste.
/// </summary>
/// <remarks>
/// Threadsicher: Änderungen laufen nacheinander und werden vor dem Übernehmen atomar gespeichert;
/// <see cref="Eintraege"/> und <see cref="Autostart"/> sind stets unveränderliche Schnappschüsse desselben Stands.
/// <see cref="Geaendert"/> kommt auf dem Thread des Aufrufers.
/// Nach <see cref="Dispose"/> werfen Laden und Ändern <see cref="ObjectDisposedException"/>.
/// </remarks>
public sealed class Kanalliste : IKanalliste, IDisposable
{
    private readonly AtomareJsonDatei<KanallisteSpeicherformat> _datei;
    private readonly SemaphoreSlim _sperre = new(1, 1);
    private readonly ILogger<Kanalliste> _logger;
    private volatile Stand _stand = Stand.Leer;

    public Kanalliste(CaveaPfade pfade, ILogger<Kanalliste> logger, TimeProvider zeit)
    {
        ArgumentNullException.ThrowIfNull(pfade);
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _datei = new AtomareJsonDatei<KanallisteSpeicherformat>(
            pfade.KanallistenDatei, KanallisteJsonKontext.Default.KanallisteSpeicherformat, logger, zeit);
    }

    public IReadOnlyList<Kanal> Eintraege => _stand.Kanaele;

    public IReadOnlySet<string> Autostart => _stand.Autostart;

    public event EventHandler? Geaendert;

    public async Task LadenAsync(CancellationToken ct)
    {
        await _sperre.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var gelesen = await _datei.LesenAsync(ct).ConfigureAwait(false);
            _stand = Bereinigen(gelesen);
        }
        finally
        {
            _sperre.Release();
        }

        GeaendertMelden();
    }

    /// <summary>
    /// Hängt den Kanal ans Ende der Rangfolge. Ist er schon enthalten, bleibt seine Position; Login und Anzeigename
    /// werden dann auf den übergebenen Stand gebracht (Twitch-Logins können sich ändern).
    /// </summary>
    public Task HinzufuegenAsync(Kanal kanal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(kanal);
        ArgumentException.ThrowIfNullOrWhiteSpace(kanal.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(kanal.Login);

        return AendernAsync(
            stand =>
            {
                var liste = stand.Kanaele;
                var index = IndexVon(liste, kanal.Id);
                if (index < 0)
                    return stand with { Kanaele = liste.Add(kanal) };
                return liste[index] == kanal ? stand : stand with { Kanaele = liste.SetItem(index, kanal) };
            },
            ct);
    }

    public Task EntfernenAsync(string kanalId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(kanalId);
        return AendernAsync(
            stand =>
            {
                var index = IndexVon(stand.Kanaele, kanalId);
                return index < 0 ? stand : new Stand(stand.Kanaele.RemoveAt(index), stand.Autostart.Remove(kanalId));
            },
            ct);
    }

    /// <param name="neuePosition">Index, den der Kanal danach hat; wird auf 0 bis Anzahl−1 beschnitten.</param>
    public Task VerschiebenAsync(string kanalId, int neuePosition, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(kanalId);
        return AendernAsync(
            stand =>
            {
                var liste = stand.Kanaele;
                var index = IndexVon(liste, kanalId);
                if (index < 0)
                    return stand;
                var ziel = Math.Clamp(neuePosition, 0, liste.Count - 1);
                return ziel == index ? stand : stand with { Kanaele = liste.RemoveAt(index).Insert(ziel, liste[index]) };
            },
            ct);
    }

    public Task AutostartSetzenAsync(string kanalId, bool an, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(kanalId);
        return AendernAsync(
            stand =>
            {
                if (IndexVon(stand.Kanaele, kanalId) < 0)
                    return stand;
                var autostart = an ? stand.Autostart.Add(kanalId) : stand.Autostart.Remove(kanalId);
                return ReferenceEquals(autostart, stand.Autostart) ? stand : stand with { Autostart = autostart };
            },
            ct);
    }

    /// <param name="aenderung">Gibt den neuen Stand zurück, oder denselben, wenn sich nichts ändert (dann wird nicht gespeichert).</param>
    private async Task AendernAsync(Func<Stand, Stand> aenderung, CancellationToken ct)
    {
        bool geaendert;
        await _sperre.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var alt = _stand;
            var neu = aenderung(alt);
            geaendert = !ReferenceEquals(neu, alt);
            if (geaendert)
            {
                // Autostart in Rangfolge, damit die Datei bei gleichem Inhalt gleich aussieht.
                var autostart = neu.Kanaele.Where(k => neu.Autostart.Contains(k.Id)).Select(k => k.Id).ToList();
                await _datei.SchreibenAsync(
                    new KanallisteSpeicherformat(KanallisteSpeicherformat.AktuelleVersion, neu.Kanaele, autostart), ct).ConfigureAwait(false);
                _stand = neu;
            }
        }
        finally
        {
            _sperre.Release();
        }

        if (geaendert)
            GeaendertMelden();
    }

    private Stand Bereinigen(KanallisteSpeicherformat? gelesen)
    {
        if (gelesen?.Kanaele is not { } kanaele)
            return Stand.Leer;

        var ergebnis = ImmutableList.CreateBuilder<Kanal>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var verworfen = 0;
        foreach (var kanal in kanaele)
        {
            if (kanal is null || string.IsNullOrWhiteSpace(kanal.Id) || string.IsNullOrWhiteSpace(kanal.Login) || !ids.Add(kanal.Id))
            {
                verworfen++;
                continue;
            }

            ergebnis.Add(string.IsNullOrWhiteSpace(kanal.Anzeigename) ? kanal with { Anzeigename = kanal.Login } : kanal);
        }

        if (verworfen > 0)
            _logger.LogWarning("{Anzahl} ungültige oder doppelte Einträge der Kanalliste verworfen.", verworfen);

        // Autostart nur für Kanäle, die in der Liste stehen; Reste (etwa von Hand bearbeitet) fallen still heraus.
        var autostart = Stand.Leer.Autostart.Union((gelesen.Autostart ?? []).OfType<string>().Where(ids.Contains));
        return new Stand(ergebnis.ToImmutable(), autostart);
    }

    private static int IndexVon(ImmutableList<Kanal> liste, string kanalId)
    {
        for (var i = 0; i < liste.Count; i++)
        {
            if (string.Equals(liste[i].Id, kanalId, StringComparison.Ordinal))
                return i;
        }

        return -1;
    }

    /// <summary>Gibt die Sperre frei; mehrfacher Aufruf ist harmlos.</summary>
    public void Dispose() => _sperre.Dispose();

    private void GeaendertMelden() => Ereignisse.Ausloesen(Geaendert, this, _logger);

    /// <summary>Ein unveränderlicher Stand: Kanäle in Rangfolge und die IDs der Kanäle mit Autostart.</summary>
    private sealed record Stand(ImmutableList<Kanal> Kanaele, ImmutableHashSet<string> Autostart)
    {
        public static readonly Stand Leer = new([], ImmutableHashSet.Create<string>(StringComparer.Ordinal));
    }
}
