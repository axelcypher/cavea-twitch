using System.Text.Json;

namespace Cavea.Wiedergabe.Streamlink;

/// <summary>Liest die verfügbaren Qualitäten aus der Ausgabe von <c>streamlink --json &lt;url&gt;</c>.</summary>
internal static class StreamlinkQualitaeten
{
    private const string Beste = "best";
    private const string Schlechteste = "worst";

    /// <returns>
    /// „best“, dann die Qualitäten von hoch nach niedrig (inklusive „audio_only“), zuletzt „worst“; leer, wenn
    /// Streamlink keine Streams fand (<c>{"error": …}</c>).
    /// </returns>
    /// <exception cref="JsonException">Wenn die Ausgabe kein JSON ist.</exception>
    public static IReadOnlyList<string> AusJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var dokument = JsonDocument.Parse(json);
        if (dokument.RootElement.ValueKind != JsonValueKind.Object
            || !dokument.RootElement.TryGetProperty("streams", out var streams)
            || streams.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        return Ordnen(streams.EnumerateObject().Select(s => s.Name).ToList());
    }

    /// <summary>Streamlink listet von niedrig nach hoch und hängt die Synonyme „worst“ und „best“ an.</summary>
    public static IReadOnlyList<string> Ordnen(IReadOnlyList<string> streamlinkReihenfolge)
    {
        ArgumentNullException.ThrowIfNull(streamlinkReihenfolge);
        var echte = streamlinkReihenfolge.Where(name => name is not (Beste or Schlechteste)).Distinct(StringComparer.Ordinal).Reverse().ToList();
        if (echte.Count == 0)
            return [];

        var ergebnis = new List<string>(echte.Count + 2);
        if (streamlinkReihenfolge.Contains(Beste))
            ergebnis.Add(Beste);
        ergebnis.AddRange(echte);
        if (streamlinkReihenfolge.Contains(Schlechteste))
            ergebnis.Add(Schlechteste);
        return ergebnis;
    }
}
