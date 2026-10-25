using System.Collections.Immutable;
using Cavea.Core.Ablage;
using Cavea.Core.Gemeinsam;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Kanaele;

/// <summary>
/// Die gespeicherte Kanalliste in Rangfolge, abgelegt als <see cref="CaveaPfade.KanallistenDatei"/>.
/// Jeder Kanal (nach <see cref="Kanal.Id"/>) kommt höchstens einmal vor.
/// </summary>
/// <remarks>
/// Threadsicher: Änderungen laufen nacheinander und werden vor dem Übernehmen atomar gespeichert;
/// <see cref="Eintraege"/> ist stets ein unveränderlicher Schnappschuss. <see cref="Geaendert"/> kommt auf dem Thread des Aufrufers.
/// Nach <see cref="Dispose"/> werfen Laden und Ändern <see cref="ObjectDisposedException"/>.
/// </remarks>
public sealed class Kanalliste : IKanalliste, IDisposable
{
    private readonly AtomareJsonDatei<KanallisteSpeicherformat> _datei;
    private readonly SemaphoreSlim _sperre = new(1, 1);
    private readonly ILogger<Kanalliste> _logger;
    private volatile ImmutableList<Kanal> _eintraege = [];

    public Kanalliste(CaveaPfade pfade, ILogger<Kanalliste> logger, TimeProvider zeit)
    {
        ArgumentNullException.ThrowIfNull(pfade);
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _datei = new AtomareJsonDatei<KanallisteSpeicherformat>(
            pfade.KanallistenDatei, KanallisteJsonKontext.Default.KanallisteSpeicherformat, logger, zeit);
    }

    public IReadOnlyList<Kanal> Eintraege => _eintraege;

    public event EventHandler? Geaendert;

    public async Task LadenAsync(CancellationToken ct)
    {
        await _sperre.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var gelesen = await _datei.LesenAsync(ct).ConfigureAwait(false);
            _eintraege = Bereinigen(gelesen?.Kanaele);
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
            liste =>
            {
                var index = IndexVon(liste, kanal.Id);
                if (index < 0)
                    return liste.Add(kanal);
                return liste[index] == kanal ? liste : liste.SetItem(index, kanal);
            },
            ct);
    }

    public Task EntfernenAsync(string kanalId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(kanalId);
        return AendernAsync(
            liste =>
            {
                var index = IndexVon(liste, kanalId);
                return index < 0 ? liste : liste.RemoveAt(index);
            },
            ct);
    }

    /// <param name="neuePosition">Index, den der Kanal danach hat; wird auf 0 bis Anzahl−1 beschnitten.</param>
    public Task VerschiebenAsync(string kanalId, int neuePosition, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(kanalId);
        return AendernAsync(
            liste =>
            {
                var index = IndexVon(liste, kanalId);
                if (index < 0)
                    return liste;
                var ziel = Math.Clamp(neuePosition, 0, liste.Count - 1);
                return ziel == index ? liste : liste.RemoveAt(index).Insert(ziel, liste[index]);
            },
            ct);
    }

    private async Task AendernAsync(Func<ImmutableList<Kanal>, ImmutableList<Kanal>> aenderung, CancellationToken ct)
    {
        bool geaendert;
        await _sperre.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var alt = _eintraege;
            var neu = aenderung(alt);
            geaendert = !ReferenceEquals(neu, alt);
            if (geaendert)
            {
                await _datei.SchreibenAsync(new KanallisteSpeicherformat(KanallisteSpeicherformat.AktuelleVersion, neu), ct).ConfigureAwait(false);
                _eintraege = neu;
            }
        }
        finally
        {
            _sperre.Release();
        }

        if (geaendert)
            GeaendertMelden();
    }

    private ImmutableList<Kanal> Bereinigen(IReadOnlyList<Kanal?>? gelesen)
    {
        if (gelesen is null)
            return [];

        var ergebnis = ImmutableList.CreateBuilder<Kanal>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var verworfen = 0;
        foreach (var kanal in gelesen)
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
        return ergebnis.ToImmutable();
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
}
