using Cavea.Core.Tracking;
using Cavea.Wiedergabe.Schattenplayer;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Schattenplayer;

public sealed class SchattenplayerAbgleichTests
{
    /// <summary>
    /// Spalten: Beschreibung, laufend („id:platz“, kommagetrennt), Ziel Platz 1, Ziel Platz 2, bekannte Kanäle,
    /// erwartet stoppen, behalten, starten. „-“ steht für null bzw. leer.
    /// </summary>
    public static TheoryData<string, string, string, string, string, string, string, string> Faelle => new()
    {
        { "nichts läuft, nichts gewünscht", "-", "-", "-", "a,b", "-", "-", "-" },
        { "zwei neue starten", "-", "a", "b", "a,b", "-", "-", "a:1,b:2" },
        { "unveränderte Zuteilung", "a:1,b:2", "a", "b", "a,b", "-", "a:1,b:2", "-" },
        { "Platzwechsel startet nicht neu", "a:1,b:2", "b", "a", "a,b", "-", "a:2,b:1", "-" },
        { "Kanal fällt heraus", "a:1,b:2", "a", "c", "a,b,c", "b", "a:1", "c:2" },
        { "beide ersetzt", "a:1,b:2", "c", "d", "c,d", "a,b", "-", "c:1,d:2" },
        { "Leer stoppt alle", "a:1,b:2", "-", "-", "a,b", "a,b", "-", "-" },
        { "unbekannter Kanal startet nicht", "-", "a", "x", "a", "-", "-", "a:1" },
        { "laufender Kanal bleibt auch ohne Kanalobjekt", "x:2", "a", "x", "a", "-", "x:2", "a:1" },
        { "nur Platz 2 belegt", "-", "-", "b", "b", "-", "-", "b:2" },
        { "gleicher Kanal auf beiden Plätzen zählt einmal", "-", "a", "a", "a", "-", "-", "a:1" },
        { "Wechsel von Platz 2 auf Platz 1", "b:2", "b", "-", "b", "-", "b:1", "-" },
    };

    [Theory]
    [MemberData(nameof(Faelle))]
    public void Gleicht_ab(string beschreibung, string laufend, string platz1, string platz2, string bekannt, string stoppen, string behalten, string starten)
    {
        var bekannteKanaele = Liste(bekannt).ToHashSet(StringComparer.Ordinal);

        var ergebnis = SchattenplayerAbgleich.Berechnen(Plaetze(laufend), new TrackingZuteilung(Wert(platz1), Wert(platz2)), bekannteKanaele.Contains);

        Assert.True(
            Liste(stoppen).SequenceEqual(ergebnis.Stoppen)
            && Plaetze(behalten).OrderBy(p => p.Key).SequenceEqual(ergebnis.Behalten.OrderBy(p => p.Key))
            && Plaetze(starten).OrderBy(p => p.Key).SequenceEqual(ergebnis.Starten.OrderBy(p => p.Key)),
            $"{beschreibung}: stoppen [{string.Join(',', ergebnis.Stoppen)}], behalten [{Text(ergebnis.Behalten)}], starten [{Text(ergebnis.Starten)}]");
    }

    private static Dictionary<string, int> Plaetze(string text) =>
        Liste(text).Select(teil => teil.Split(':')).ToDictionary(t => t[0], t => int.Parse(t[1], System.Globalization.CultureInfo.InvariantCulture), StringComparer.Ordinal);

    private static List<string> Liste(string text) => text == "-" ? [] : [.. text.Split(',')];

    private static string? Wert(string text) => text == "-" ? null : text;

    private static string Text(IReadOnlyDictionary<string, int> plaetze) =>
        string.Join(',', plaetze.OrderBy(p => p.Key).Select(p => $"{p.Key}:{p.Value}"));
}
