namespace Cavea.Core.Tracking;

/// <summary>
/// Verteilt die zwei Tracking-Plätze nach den Regeln aus CONTEXT.md:
/// <list type="bullet">
/// <item>Kandidaten sind die offenen Streams, die gerade live sind.</item>
/// <item>Platz 1: Session-Vorrang, sonst (wenn der Vordergrund-Platz aktiv ist) der Stream im Vordergrund, sonst der erste nach Rangfolge.</item>
/// <item>Platz 2: der erste verbleibende Kandidat nach Rangfolge.</item>
/// <item>Rangfolge: erst die Kanäle der Kanalliste in ihrer Reihenfolge, dann offene Kanäle außerhalb der Liste in Tab-Reihenfolge.</item>
/// </list>
/// </summary>
/// <remarks>Zustandslos und threadsicher.</remarks>
public sealed class TrackingPlaner : ITrackingPlaner
{
    public TrackingZuteilung Planen(TrackingLage lage)
    {
        ArgumentNullException.ThrowIfNull(lage);

        var kandidaten = Kandidaten(lage);
        if (kandidaten.Count == 0)
            return TrackingZuteilung.Leer;

        var rangfolge = NachRangfolge(kandidaten, lage.Rangfolge);
        var platz1 = Platz1(lage, kandidaten) ?? rangfolge[0];
        var platz2 = rangfolge.FirstOrDefault(id => !string.Equals(id, platz1, StringComparison.Ordinal));
        return new TrackingZuteilung(platz1, platz2);
    }

    /// <summary>Offene und live laufende Kanäle in Tab-Reihenfolge, ohne Duplikate.</summary>
    private static List<string> Kandidaten(TrackingLage lage)
    {
        var kandidaten = new List<string>();
        var gesehen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in lage.OffeneKanaele)
        {
            if (!string.IsNullOrEmpty(id) && lage.LiveKanaele.Contains(id) && gesehen.Add(id))
                kandidaten.Add(id);
        }

        return kandidaten;
    }

    private static List<string> NachRangfolge(List<string> kandidaten, IReadOnlyList<string> rangfolge)
    {
        var offen = new HashSet<string>(kandidaten, StringComparer.Ordinal);
        var geordnet = new List<string>(kandidaten.Count);
        foreach (var id in rangfolge)
        {
            if (id is not null && offen.Remove(id))
                geordnet.Add(id);
        }

        // Kanäle außerhalb der Kanalliste folgen in Tab-Reihenfolge.
        geordnet.AddRange(kandidaten.Where(offen.Contains));
        return geordnet;
    }

    private static string? Platz1(TrackingLage lage, List<string> kandidaten)
    {
        if (lage.SessionVorrang is { } vorrang && kandidaten.Contains(vorrang, StringComparer.Ordinal))
            return vorrang;
        if (lage.VordergrundPlatzAktiv && lage.VordergrundKanal is { } vordergrund && kandidaten.Contains(vordergrund, StringComparer.Ordinal))
            return vordergrund;
        return null;
    }
}
