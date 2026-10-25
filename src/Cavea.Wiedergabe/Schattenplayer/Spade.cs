using System.Text;
using System.Text.Json;

namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>Ein <c>minute-watched</c>-Ereignis, das Twitchs eigener Player abgeschickt hat.</summary>
/// <param name="KanalId"><c>channel_id</c>; daran lassen sich fremde Player (etwa eine Vorschau) aussortieren.</param>
/// <param name="MinutenGezaehlt"><c>minutes_logged</c>: Minuten, die Twitch in dieser Sitzung schon zählt.</param>
/// <param name="Angemeldet">Ob eine <c>user_id</c> mitgeschickt wurde (anonyme Zuschauer haben keine).</param>
internal sealed record MinuteWatched(string? KanalId, string? Player, int? MinutenGezaehlt, bool? Angemeldet);

/// <summary>
/// Twitchs Tracking-Format („Spade“): ein JSON-Array von Ereignissen, verschickt roh, als Base64 oder als
/// Formularfeld <c>data=&lt;Base64&gt;</c>.
/// </summary>
internal static class Spade
{
    private const string MinuteWatchedName = "minute-watched";

    /// <summary>Liefert den Klartext, wenn der Anfragerumpf nach Tracking-Ereignissen aussieht, sonst null.</summary>
    public static string? Entschluesseln(string rumpf)
    {
        ArgumentNullException.ThrowIfNull(rumpf);
        foreach (var kandidat in Kandidaten(rumpf))
        {
            if (kandidat.Contains("\"event\"", StringComparison.Ordinal))
                return kandidat;
        }

        return null;
    }

    /// <summary>Alle <c>minute-watched</c>-Ereignisse im Klartext; leer bei anderen Ereignissen oder unlesbarem JSON.</summary>
    public static IReadOnlyList<MinuteWatched> MinuteWatchedLesen(string klartext)
    {
        ArgumentNullException.ThrowIfNull(klartext);
        if (!klartext.Contains(MinuteWatchedName, StringComparison.Ordinal))
            return [];

        try
        {
            using var dokument = JsonDocument.Parse(klartext);
            var wurzel = dokument.RootElement;
            IEnumerable<JsonElement> elemente = wurzel.ValueKind == JsonValueKind.Array ? wurzel.EnumerateArray() : [wurzel];

            var gefunden = new List<MinuteWatched>();
            foreach (var element in elemente)
            {
                if (element.ValueKind != JsonValueKind.Object
                    || !element.TryGetProperty("event", out var name)
                    || name.ValueKind != JsonValueKind.String
                    || name.GetString() != MinuteWatchedName)
                {
                    continue;
                }

                element.TryGetProperty("properties", out var eigenschaften);
                gefunden.Add(new MinuteWatched(
                    Kennung(eigenschaften, "channel_id"),
                    Kennung(eigenschaften, "player"),
                    Zahl(eigenschaften, "minutes_logged"),
                    Angemeldet(eigenschaften)));
            }

            return gefunden;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static IEnumerable<string> Kandidaten(string rumpf)
    {
        yield return rumpf;

        var feld = rumpf.Split('&').FirstOrDefault(teil => teil.StartsWith("data=", StringComparison.Ordinal));
        var wert = feld is null ? rumpf : Uri.UnescapeDataString(feld["data=".Length..]);
        if (!string.Equals(wert, rumpf, StringComparison.Ordinal))
            yield return wert;

        string? dekodiert = null;
        try
        {
            dekodiert = Encoding.UTF8.GetString(Convert.FromBase64String(wert.Trim()));
        }
        catch (FormatException)
        {
        }

        if (dekodiert is not null)
            yield return dekodiert;
    }

    /// <summary>Text- oder Zahlenwert als Zeichenkette (Twitch schickt IDs mal so, mal so).</summary>
    private static string? Kennung(JsonElement eigenschaften, string name)
    {
        if (eigenschaften.ValueKind != JsonValueKind.Object || !eigenschaften.TryGetProperty(name, out var wert))
            return null;
        return wert.ValueKind switch
        {
            JsonValueKind.String => wert.GetString(),
            JsonValueKind.Number => wert.GetRawText(),
            _ => null,
        };
    }

    private static int? Zahl(JsonElement eigenschaften, string name) =>
        eigenschaften.ValueKind == JsonValueKind.Object
        && eigenschaften.TryGetProperty(name, out var wert)
        && wert.ValueKind == JsonValueKind.Number
        && wert.TryGetInt32(out var zahl)
            ? zahl
            : null;

    private static bool? Angemeldet(JsonElement eigenschaften)
    {
        if (eigenschaften.ValueKind != JsonValueKind.Object)
            return null;
        if (!eigenschaften.TryGetProperty("user_id", out var nutzer))
            return false;
        return nutzer.ValueKind switch
        {
            JsonValueKind.Number => nutzer.TryGetInt64(out var id) && id != 0,
            JsonValueKind.String => nutzer.GetString() is { Length: > 0 } id && id != "0",
            _ => false,
        };
    }
}
