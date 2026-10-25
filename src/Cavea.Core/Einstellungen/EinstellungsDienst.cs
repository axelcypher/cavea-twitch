using Cavea.Core.Ablage;
using Cavea.Core.Gemeinsam;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Einstellungen;

/// <summary>
/// Hält die Einstellungen im Speicher und schreibt jede Änderung atomar nach <see cref="CaveaPfade.EinstellungsDatei"/>.
/// Werte außerhalb der gültigen Bereiche werden beim Laden und Ändern beschnitten.
/// </summary>
/// <remarks>
/// Threadsicher; Änderungen werden nacheinander angewendet, <see cref="Geaendert"/> kommt auf dem Thread des Aufrufers.
/// Nach <see cref="Dispose"/> werfen Laden und Ändern <see cref="ObjectDisposedException"/>; <see cref="Aktuell"/> bleibt lesbar.
/// </remarks>
public sealed class EinstellungsDienst : IEinstellungen, IDisposable
{
    private readonly AtomareJsonDatei<Einstellungen> _datei;
    private readonly SemaphoreSlim _sperre = new(1, 1);
    private readonly ILogger<EinstellungsDienst> _logger;
    private Einstellungen _aktuell = new();

    public EinstellungsDienst(CaveaPfade pfade, ILogger<EinstellungsDienst> logger, TimeProvider zeit)
    {
        ArgumentNullException.ThrowIfNull(pfade);
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _datei = new AtomareJsonDatei<Einstellungen>(pfade.EinstellungsDatei, EinstellungenJson.TypInfo, logger, zeit);
    }

    public Einstellungen Aktuell => Volatile.Read(ref _aktuell);

    public event EventHandler? Geaendert;

    public async Task LadenAsync(CancellationToken ct)
    {
        await _sperre.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var gelesen = await _datei.LesenAsync(ct).ConfigureAwait(false);
            var neu = gelesen is null
                ? new Einstellungen()
                : EinstellungsRegeln.Begrenzen(EinstellungsRegeln.Migrieren(gelesen, _logger));
            Volatile.Write(ref _aktuell, neu);
        }
        finally
        {
            _sperre.Release();
        }

        GeaendertMelden();
    }

    /// <summary>
    /// Wendet die Änderung auf den aktuellen Stand an, beschneidet das Ergebnis auf gültige Werte, speichert atomar
    /// und meldet danach <see cref="Geaendert"/>. Ohne tatsächliche Änderung wird weder gespeichert noch gemeldet.
    /// </summary>
    /// <remarks>Schlägt das Speichern fehl, bleibt der bisherige Stand gültig und die Ausnahme geht an den Aufrufer.</remarks>
    public async Task AendernAsync(Func<Einstellungen, Einstellungen> aenderung, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(aenderung);
        bool geaendert;
        await _sperre.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var alt = _aktuell;
            var neu = EinstellungsRegeln.Begrenzen(
                aenderung(alt) ?? throw new InvalidOperationException("Die Änderung lieferte keine Einstellungen."));
            geaendert = !neu.Equals(alt);
            if (geaendert)
            {
                await _datei.SchreibenAsync(neu, ct).ConfigureAwait(false);
                Volatile.Write(ref _aktuell, neu);
            }
        }
        finally
        {
            _sperre.Release();
        }

        if (geaendert)
            GeaendertMelden();
    }

    /// <summary>Gibt die Sperre frei; mehrfacher Aufruf ist harmlos.</summary>
    public void Dispose() => _sperre.Dispose();

    private void GeaendertMelden() => Ereignisse.Ausloesen(Geaendert, this, _logger);
}
