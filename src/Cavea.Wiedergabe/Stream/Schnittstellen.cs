using Cavea.Core.Kanaele;

namespace Cavea.Wiedergabe.Stream;

public enum WiedergabeZustand
{
    /// <summary>Noch an kein Fenster gebunden.</summary>
    Wartet,

    /// <summary>Streamlink startet bzw. mpv öffnet den Stream.</summary>
    Startet,

    Puffert,
    Spielt,

    /// <summary>Der Kanal sendet nicht (mehr); die Wiedergabe versucht es nicht automatisch erneut.</summary>
    Offline,

    /// <summary>Wiedergabe abgebrochen; <see cref="IStreamWiedergabe.Fehlermeldung"/> sagt warum, ein automatischer Neustart läuft ggf.</summary>
    Fehler,

    /// <summary>Freigegeben.</summary>
    Beendet,
}

/// <summary>
/// Ein Stream im eingebetteten mpv: Streamlink-Unterprozess plus libmpv-Instanz, gebunden an ein Fenster-Handle.
/// Bricht der Stream ab, während der Kanal live ist, startet die Wiedergabe selbst neu (mit wachsendem Abstand).
/// </summary>
/// <remarks>
/// Methoden und Eigenschaften sind threadsicher; <see cref="ZustandGeaendert"/> kommt auf einem Hintergrund-Thread.
/// Das Fenster-Handle darf während der Lebensdauer nicht zerstört werden; beim Umhängen zwischen Tab und Kachel
/// wird das Host-Steuerelement verschoben, nicht neu erzeugt.
/// </remarks>
public interface IStreamWiedergabe : IAsyncDisposable
{
    Kanal Kanal { get; }

    WiedergabeZustand Zustand { get; }

    /// <summary>Deutsche, nutzertaugliche Beschreibung des letzten Fehlers.</summary>
    string? Fehlermeldung { get; }

    event EventHandler? ZustandGeaendert;

    /// <summary>0 bis 100.</summary>
    int Lautstaerke { get; set; }

    bool Stumm { get; set; }

    /// <summary>
    /// Ob das Bild gerade zu sehen ist. Hintergrund-Tabs setzen es auf false, damit mpv das Video nicht weiter
    /// dekodiert (Ton und Verbindung laufen weiter); Standard ist true.
    /// </summary>
    bool Sichtbar
    {
        get => true;
        set { }
    }

    /// <summary>Streamlink-Qualitätsangabe der laufenden Sitzung.</summary>
    string Qualitaet { get; }

    /// <summary>Von Streamlink gemeldete verfügbare Qualitäten, sobald bekannt (sonst leer).</summary>
    IReadOnlyList<string> VerfuegbareQualitaeten { get; }

    /// <summary>
    /// Bindet mpv an das Fenster und startet die Wiedergabe; wartet bei Bedarf, bis das Fensterhandle erzeugt ist.
    /// Klicks ins Bild meldet die Wiedergabe über <see cref="Mpv.IMpvFenster.Klick"/> und <see cref="Mpv.IMpvFenster.Doppelklick"/>.
    /// Nur einmal aufrufbar, auf dem UI-Thread.
    /// </summary>
    Task StartenAsync(Mpv.IMpvFenster fenster, CancellationToken ct);

    Task QualitaetSetzenAsync(string qualitaet, CancellationToken ct);

    /// <summary>Beendet Streamlink und mpv-Wiedergabe und startet beides neu.</summary>
    Task NeuStartenAsync(CancellationToken ct);
}

public interface IStreamWiedergabeFabrik
{
    /// <summary>Prüft, ob libmpv und Streamlink vorhanden sind; liefert sonst eine nutzertaugliche Erklärung.</summary>
    bool IstBereit(out string? problem);

    IStreamWiedergabe Erzeugen(Kanal kanal);
}
