using Cavea.Core.Ablage;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Gemeinsam;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Einstellungen;

/// <summary>
/// Hält die Einstellungen im Speicher und schreibt jede Änderung atomar nach <see cref="CaveaPfade.EinstellungsDatei"/>.
/// Werte außerhalb der gültigen Bereiche werden beim Laden und Ändern beschnitten.
/// </summary>
/// <remarks>
/// <para>
/// Twitch-Client-ID und Yamtrack-Adresse aus der Windows-Anmeldeinformationsverwaltung (<see cref="Zugangsvorgaben"/>)
/// haben Vorrang: <see cref="Aktuell"/> zeigt sie, gespeichert werden sie nie, und Änderungen an ihnen bleiben ohne
/// Wirkung, solange es die Vorgabe gibt. Gelesen werden sie einmal in <see cref="LadenAsync"/>, nach den eigenen
/// Verweisen der gespeicherten Einstellungen (<see cref="ZugangsvorgabenQuelle.Laden"/>).
/// </para>
/// <para>
/// Threadsicher; Änderungen werden nacheinander angewendet, <see cref="Geaendert"/> kommt auf dem Thread des Aufrufers.
/// Nach <see cref="Dispose"/> werfen Laden und Ändern <see cref="ObjectDisposedException"/>; <see cref="Aktuell"/> bleibt lesbar.
/// </para>
/// </remarks>
public sealed class EinstellungsDienst : IEinstellungen, IDisposable
{
    private readonly AtomareJsonDatei<Einstellungen> _datei;
    private readonly SemaphoreSlim _sperre = new(1, 1);
    private readonly ILogger<EinstellungsDienst> _logger;
    private readonly ZugangsvorgabenQuelle _quelle;
    private Zugangsvorgaben _vorgaben;
    private Einstellungen _gespeichert = new();
    private Einstellungen _aktuell;

    /// <param name="pfade">Ablageorte der App.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="zeit">Zeitquelle für das atomare Schreiben.</param>
    /// <param name="quelle">Liest die Werte aus der Windows-Anmeldeinformationsverwaltung; ohne Angabe keine.</param>
    public EinstellungsDienst(CaveaPfade pfade, ILogger<EinstellungsDienst> logger, TimeProvider zeit, ZugangsvorgabenQuelle? quelle = null)
    {
        ArgumentNullException.ThrowIfNull(pfade);
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _quelle = quelle ?? new ZugangsvorgabenQuelle(Zugangsvorgaben.Keine);
        _vorgaben = _quelle.Aktuell;
        _aktuell = MitVorgaben(_gespeichert);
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
            _gespeichert = neu;
            _vorgaben = _quelle.Laden(neu);
            Volatile.Write(ref _aktuell, MitVorgaben(neu));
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
            var alt = _gespeichert;
            var neu = OhneVorgaben(
                EinstellungsRegeln.Begrenzen(
                    aenderung(_aktuell) ?? throw new InvalidOperationException("Die Änderung lieferte keine Einstellungen.")),
                alt);
            geaendert = !neu.Equals(alt);
            if (geaendert)
            {
                await _datei.SchreibenAsync(neu, ct).ConfigureAwait(false);
                _gespeichert = neu;
                Volatile.Write(ref _aktuell, MitVorgaben(neu));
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

    /// <summary>Was die App sieht: gespeicherte Einstellungen, überlagert von den Vorgaben.</summary>
    private Einstellungen MitVorgaben(Einstellungen gespeichert) => gespeichert with
    {
        TwitchClientId = _vorgaben.TwitchClientId ?? gespeichert.TwitchClientId,
        YamtrackAdresse = _vorgaben.YamtrackAdresse ?? gespeichert.YamtrackAdresse,
    };

    /// <summary>Was gespeichert wird: Vorgegebene Felder behalten ihren bisher gespeicherten Wert.</summary>
    private Einstellungen OhneVorgaben(Einstellungen neu, Einstellungen bisher) => neu with
    {
        TwitchClientId = _vorgaben.TwitchClientId is null ? neu.TwitchClientId : bisher.TwitchClientId,
        YamtrackAdresse = _vorgaben.YamtrackAdresse is null ? neu.YamtrackAdresse : bisher.YamtrackAdresse,
    };
}
