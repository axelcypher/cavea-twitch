namespace Cavea.Core.Tracking;

/// <summary>Alles, was die Verteilung der zwei Tracking-Plätze bestimmt.</summary>
/// <param name="OffeneKanaele">Kanal-IDs aller offenen Streams (eigene Stream-Tabs und Kacheln), in Tab-Reihenfolge.</param>
/// <param name="VordergrundKanal">Stream im Vordergrund; bei Multiview die ausgewählte Kachel.</param>
/// <param name="VordergrundPlatzAktiv">Ob Platz 1 dem Vordergrund gehört; sonst geht er wie Platz 2 nach Rangfolge.</param>
/// <param name="SessionVorrang">Für die laufende Sitzung an Platz 1 angehefteter Kanal; schlägt Vordergrund und Rangfolge.</param>
/// <param name="Rangfolge">Kanal-IDs der Kanalliste in Rangfolge.</param>
/// <param name="LiveKanaele">Kanal-IDs, die gerade live sind; nur sie können getrackt werden.</param>
public sealed record TrackingLage(
    IReadOnlyList<string> OffeneKanaele,
    string? VordergrundKanal,
    bool VordergrundPlatzAktiv,
    string? SessionVorrang,
    IReadOnlyList<string> Rangfolge,
    IReadOnlySet<string> LiveKanaele);

/// <summary>Welcher Kanal welchen Tracking-Platz hat.</summary>
/// <param name="Platz1">Vordergrund-Platz.</param>
/// <param name="Platz2">Zweiter Platz, immer nach Rangfolge.</param>
public sealed record TrackingZuteilung(string? Platz1, string? Platz2)
{
    public static TrackingZuteilung Leer { get; } = new(null, null);

    public IEnumerable<string> Kanaele
    {
        get
        {
            if (Platz1 is not null) yield return Platz1;
            if (Platz2 is not null) yield return Platz2;
        }
    }
}

/// <summary>Reine Entscheidungslogik: verteilt die Tracking-Plätze nach den Regeln aus CONTEXT.md.</summary>
public interface ITrackingPlaner
{
    TrackingZuteilung Planen(TrackingLage lage);
}
