using Cavea.Core.Tracking;

namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>Was zu tun ist, damit die laufenden Schattenplayer der Zuteilung entsprechen.</summary>
/// <param name="Stoppen">Kanal-IDs, deren Schattenplayer endet.</param>
/// <param name="Behalten">Laufende Kanäle mit ihrem (womöglich neuen) Platz; sie laufen ohne Neustart weiter.</param>
/// <param name="Starten">Neue Kanäle mit ihrem Platz.</param>
internal sealed record AbgleichErgebnis(
    IReadOnlyList<string> Stoppen,
    IReadOnlyDictionary<string, int> Behalten,
    IReadOnlyDictionary<string, int> Starten);

/// <summary>Reine Abgleichslogik der <see cref="SchattenplayerVerwaltung"/>.</summary>
internal static class SchattenplayerAbgleich
{
    /// <param name="laufend">Kanal-ID → Platz der laufenden Schattenplayer.</param>
    /// <param name="ziel">Gewünschte Zuteilung; bei abgeschaltetem Tracking <see cref="TrackingZuteilung.Leer"/>.</param>
    /// <param name="startbar">Ob sich für eine Kanal-ID ein Schattenplayer starten lässt (Kanal bekannt).</param>
    public static AbgleichErgebnis Berechnen(IReadOnlyDictionary<string, int> laufend, TrackingZuteilung ziel, Func<string, bool> startbar)
    {
        ArgumentNullException.ThrowIfNull(laufend);
        ArgumentNullException.ThrowIfNull(ziel);
        ArgumentNullException.ThrowIfNull(startbar);

        var gewuenscht = new Dictionary<string, int>(StringComparer.Ordinal);
        if (ziel.Platz1 is { } platz1)
            gewuenscht[platz1] = 1;
        if (ziel.Platz2 is { } platz2)
            gewuenscht.TryAdd(platz2, 2);

        var stoppen = laufend.Keys.Where(id => !gewuenscht.ContainsKey(id)).Order(StringComparer.Ordinal).ToList();
        var behalten = new Dictionary<string, int>(StringComparer.Ordinal);
        var starten = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, platz) in gewuenscht)
        {
            if (laufend.ContainsKey(id))
                behalten[id] = platz;
            else if (startbar(id))
                starten[id] = platz;
        }

        return new AbgleichErgebnis(stoppen, behalten, starten);
    }
}
