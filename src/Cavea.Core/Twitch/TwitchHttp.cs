using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Cavea.Core.Twitch;

/// <summary>Gemeinsame Hilfen zum Lesen von Twitch-Antworten.</summary>
internal static class TwitchHttp
{
    /// <exception cref="TwitchFehler">Wenn der Körper kein passendes JSON ist.</exception>
    public static async Task<T> LesenAsync<T>(HttpResponseMessage antwort, JsonTypeInfo<T> typ, CancellationToken ct)
    {
        try
        {
            return await antwort.Content.ReadFromJsonAsync(typ, ct).ConfigureAwait(false)
                ?? throw new JsonException("Die Antwort war leer.");
        }
        catch (JsonException ex)
        {
            throw new TwitchFehler("Twitch hat eine unerwartete Antwort geliefert.", ex);
        }
    }

    /// <summary>Liest die Fehlerantwort <c>{"status","error","message"}</c>; null, wenn der Körper anders aussieht.</summary>
    public static async Task<TwitchFehlerAntwort?> FehlerLesenAsync(HttpResponseMessage antwort, CancellationToken ct)
    {
        try
        {
            return await antwort.Content.ReadFromJsonAsync(TwitchJson.Default.TwitchFehlerAntwort, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or HttpRequestException)
        {
            return null;
        }
    }

    /// <summary>Die Meldung von Twitch (englisch), soweit vorhanden.</summary>
    public static string Meldung(TwitchFehlerAntwort? fehler) =>
        fehler?.Meldung is { Length: > 0 } meldung ? meldung : fehler?.Fehler ?? "";
}
