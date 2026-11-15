namespace Cavea.Core.Kanaele;

/// <summary>
/// Die in der App gespeicherten Kanäle. Die Reihenfolge ist die Rangfolge: Sie bestimmt,
/// wer bei Konkurrenz einen Tracking-Platz bekommt.
/// </summary>
/// <remarks>Ereignisse können auf beliebigen Threads kommen.</remarks>
public interface IKanalliste
{
    /// <summary>Alle Kanäle in Rangfolge (Index 0 = höchster Rang).</summary>
    IReadOnlyList<Kanal> Eintraege { get; }

    /// <summary>IDs der Kanäle mit Autostart: Cavea öffnet ihren Stream, sobald sie live gehen. Nur Kanäle aus <see cref="Eintraege"/>.</summary>
    IReadOnlySet<string> Autostart { get; }

    event EventHandler? Geaendert;

    Task LadenAsync(CancellationToken ct);

    /// <summary>Hängt den Kanal ans Ende der Rangfolge; ist er schon enthalten, passiert nichts.</summary>
    Task HinzufuegenAsync(Kanal kanal, CancellationToken ct);

    /// <summary>Entfernt den Kanal samt seinem Autostart.</summary>
    Task EntfernenAsync(string kanalId, CancellationToken ct);

    /// <summary>Verschiebt einen Kanal an eine neue Position der Rangfolge (wird auf gültige Grenzen beschnitten).</summary>
    Task VerschiebenAsync(string kanalId, int neuePosition, CancellationToken ct);

    /// <summary>Schaltet den Autostart eines Kanals ein oder aus; für Kanäle außerhalb der Kanalliste passiert nichts.</summary>
    Task AutostartSetzenAsync(string kanalId, bool an, CancellationToken ct);
}

/// <summary>Beobachtet, welche Kanäle der Kanalliste und welche geöffneten Kanäle gerade live sind.</summary>
public interface ILiveStatusDienst : IAsyncDisposable
{
    /// <summary>Letzter bekannter Status je Kanal-ID; unbekannte Kanäle fehlen.</summary>
    IReadOnlyDictionary<string, LiveStatus> Aktuell { get; }

    /// <summary>Nach jeder Abfrage, bei der sich mindestens ein Status geändert hat.</summary>
    event EventHandler? Geaendert;

    /// <summary>Startet die regelmäßige Abfrage (Kanalliste plus <see cref="Beobachten"/>).</summary>
    void Starten();

    /// <summary>Zusätzlich beobachtete Kanäle, etwa geöffnete Streams außerhalb der Kanalliste.</summary>
    void Beobachten(IEnumerable<string> kanalIds);

    /// <summary>Fragt sofort ab, statt auf das nächste Intervall zu warten.</summary>
    Task AktualisierenAsync(CancellationToken ct);
}

/// <summary>Löst Eingaben wie „papaplatte“ oder „twitch.tv/papaplatte“ in Kanäle auf.</summary>
public interface IKanalAufloeser
{
    /// <returns>Den Kanal oder null, wenn es keinen Account mit diesem Login gibt.</returns>
    Task<Kanal?> AufloesenAsync(string eingabe, CancellationToken ct);

    /// <summary>Kanäle, denen der angemeldete Nutzer auf Twitch folgt (für den Import in die Kanalliste).</summary>
    Task<IReadOnlyList<Kanal>> GefolgteKanaeleAsync(CancellationToken ct);
}
