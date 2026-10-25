using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Cavea.Prototyp.Schattenplayer;

/// <summary>Ein minute-watched-Ereignis, das Twitchs eigener Player abgeschickt hat.</summary>
/// <remarks>Versteckt, Stumm, Zustand und Qualitaet sind das, was Twitchs Player selbst über sich meldet.</remarks>
internal sealed record MinuteWatched(
    DateTime Zeit,
    string? KanalId,
    string? Player,
    int? MinutenGezaehlt,
    bool? Angemeldet,
    bool? Versteckt,
    bool? Stumm,
    string? Zustand,
    string? Qualitaet)
{
    public string Kurzform => $"hidden={Ja(Versteckt)}, muted={Ja(Stumm)}, {Zustand ?? "?"}, {Qualitaet ?? "?"}";

    public string Herkunft => $"channel_id={KanalId ?? "?"}, player={Player ?? "?"}";

    private static string Ja(bool? wert) => wert switch { true => "ja", false => "nein", _ => "?" };
}

/// <summary>
/// Liest über das DevTools-Protokoll mit, welche Tracking-Ereignisse die Kanalseite an Twitch schickt.
/// minute-watched ist das Signal, an dem Twitch Watchtime, Streaks und Kanalpunkte festmacht.
/// </summary>
internal sealed class TrackingMitschnitt(CoreWebView2 web, string kanal, Protokoll protokoll, string beispielDatei)
{
    private readonly HashSet<string> _gesehen = [];

    public List<MinuteWatched> Ereignisse { get; } = [];

    /// <summary>POST-Anfragen, deren Rumpf nach Tracking-Ereignis aussieht – zeigt, ob das Mitlesen überhaupt greift.</summary>
    public int TrackingAnfragen { get; private set; }

    public async Task StartenAsync()
    {
        web.GetDevToolsProtocolEventReceiver("Network.requestWillBeSent").DevToolsProtocolEventReceived += AnfrageGesehen;
        web.GetDevToolsProtocolEventReceiver("Target.attachedToTarget").DevToolsProtocolEventReceived += ZielAngehaengt;
        await web.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
        // Worker und eingebettete Frames melden ihre Anfragen in eigenen Sitzungen.
        await web.CallDevToolsProtocolMethodAsync(
            "Target.setAutoAttach", """{"autoAttach":true,"waitForDebuggerOnStart":false,"flatten":true}""");
    }

    private async void ZielAngehaengt(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
            var sitzung = doc.RootElement.GetProperty("sessionId").GetString()!;
            await web.CallDevToolsProtocolMethodForSessionAsync(sitzung, "Network.enable", "{}");
        }
        catch (Exception ex)
        {
            protokoll.Schreiben($"{kanal}: Mitlesen in Unterziel fehlgeschlagen ({ex.Message})");
        }
    }

    private async void AnfrageGesehen(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
            var wurzel = doc.RootElement;
            var anfrage = wurzel.GetProperty("request");
            if (anfrage.GetProperty("method").GetString() != "POST") return;

            var anfrageId = wurzel.GetProperty("requestId").GetString()!;
            if (!_gesehen.Add(anfrageId)) return;

            var rumpf = Rumpf(anfrage);
            if (rumpf is null && anfrage.TryGetProperty("hasPostData", out var hat) && hat.ValueKind == JsonValueKind.True)
                rumpf = await RumpfNachladenAsync(e.SessionId, anfrageId);
            if (rumpf is null) return;

            var text = Spade.Entschluesseln(rumpf);
            if (text is null) return;
            TrackingAnfragen++;

            foreach (var ereignis in Spade.MinuteWatched(text))
            {
                Ereignisse.Add(ereignis.Ereignis);
                protokoll.Schreiben(
                    $"{kanal}: minute-watched #{Ereignisse.Count} (minutes_logged={ereignis.Ereignis.MinutenGezaehlt?.ToString() ?? "?"}, " +
                    $"angemeldet={(ereignis.Ereignis.Angemeldet switch { true => "ja", false => "nein", _ => "?" })}, {ereignis.Ereignis.Kurzform}, " +
                    $"{ereignis.Ereignis.Herkunft})");
                if (Ereignisse.Count == 1)
                    await File.WriteAllTextAsync(beispielDatei, ereignis.Rohdaten);
            }
        }
        catch (Exception ex)
        {
            protokoll.Schreiben($"{kanal}: Anfrage nicht auswertbar ({ex.Message})");
        }
    }

    private static string? Rumpf(JsonElement anfrage)
    {
        if (anfrage.TryGetProperty("postData", out var daten) && daten.ValueKind == JsonValueKind.String)
            return daten.GetString();

        if (anfrage.TryGetProperty("postDataEntries", out var eintraege) && eintraege.ValueKind == JsonValueKind.Array)
        {
            var bytes = new List<byte>();
            foreach (var eintrag in eintraege.EnumerateArray())
                if (eintrag.TryGetProperty("bytes", out var b) && b.GetString() is { } base64)
                    bytes.AddRange(Convert.FromBase64String(base64));
            return Encoding.UTF8.GetString([.. bytes]);
        }

        return null;
    }

    private async Task<string?> RumpfNachladenAsync(string sitzung, string anfrageId)
    {
        var parameter = JsonSerializer.Serialize(new { requestId = anfrageId });
        try
        {
            var antwort = string.IsNullOrEmpty(sitzung)
                ? await web.CallDevToolsProtocolMethodAsync("Network.getRequestPostData", parameter)
                : await web.CallDevToolsProtocolMethodForSessionAsync(sitzung, "Network.getRequestPostData", parameter);
            using var doc = JsonDocument.Parse(antwort);
            var daten = doc.RootElement.GetProperty("postData").GetString();
            var istBase64 = doc.RootElement.TryGetProperty("base64Encoded", out var b) && b.ValueKind == JsonValueKind.True;
            return istBase64 && daten is not null ? Encoding.UTF8.GetString(Convert.FromBase64String(daten)) : daten;
        }
        catch (Exception)
        {
            // Beacons sind beim Nachfragen oft schon verschickt und nicht mehr abrufbar.
            return null;
        }
    }
}

/// <summary>Twitchs Tracking-Format („Spade“): JSON, Base64 oder Formularfeld data=&lt;Base64&gt;.</summary>
internal static class Spade
{
    /// <summary>Liefert den Klartext, wenn der Rumpf nach Tracking-Ereignissen aussieht, sonst null.</summary>
    public static string? Entschluesseln(string rumpf)
    {
        foreach (var kandidat in Kandidaten(rumpf))
            if (kandidat.Contains("\"event\"", StringComparison.Ordinal))
                return kandidat;
        return null;
    }

    public static IEnumerable<(MinuteWatched Ereignis, string Rohdaten)> MinuteWatched(string text)
    {
        if (!text.Contains("minute-watched", StringComparison.Ordinal)) return [];

        var gefunden = new List<(MinuteWatched, string)>();
        try
        {
            using var doc = JsonDocument.Parse(text);
            var wurzel = doc.RootElement;
            var elemente = wurzel.ValueKind == JsonValueKind.Array ? wurzel.EnumerateArray().ToList() : [wurzel];
            foreach (var element in elemente)
            {
                if (element.ValueKind != JsonValueKind.Object
                    || !element.TryGetProperty("event", out var name)
                    || name.GetString() != "minute-watched")
                    continue;

                element.TryGetProperty("properties", out var eigenschaften);
                gefunden.Add((
                    new MinuteWatched(
                        DateTime.Now,
                        Text(eigenschaften, "channel_id"),
                        Text(eigenschaften, "player"),
                        MinutenGezaehlt(eigenschaften),
                        Angemeldet(eigenschaften),
                        Bool(eigenschaften, "hidden"),
                        Bool(eigenschaften, "muted"),
                        Text(eigenschaften, "player_state"),
                        Text(eigenschaften, "quality")),
                    element.GetRawText()));
            }
        }
        catch (JsonException)
        {
            // Unbekanntes Format: das Ereignis zählt trotzdem, nur ohne Details.
        }

        return gefunden.Count > 0 ? gefunden : [(new MinuteWatched(DateTime.Now, null, null, null, null, null, null, null, null), text)];
    }

    private static IEnumerable<string> Kandidaten(string rumpf)
    {
        yield return rumpf;

        var wert = rumpf.Split('&').FirstOrDefault(teil => teil.StartsWith("data=", StringComparison.Ordinal)) is { } feld
            ? Uri.UnescapeDataString(feld[5..])
            : rumpf;
        if (wert != rumpf)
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

    private static int? MinutenGezaehlt(JsonElement eigenschaften) =>
        eigenschaften.ValueKind == JsonValueKind.Object
        && eigenschaften.TryGetProperty("minutes_logged", out var m)
        && m.ValueKind == JsonValueKind.Number
            ? m.GetInt32()
            : null;

    private static bool? Bool(JsonElement eigenschaften, string name) =>
        eigenschaften.ValueKind == JsonValueKind.Object
        && eigenschaften.TryGetProperty(name, out var p)
        && p.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? p.GetBoolean()
            : null;

    private static string? Text(JsonElement eigenschaften, string name) =>
        eigenschaften.ValueKind == JsonValueKind.Object
        && eigenschaften.TryGetProperty(name, out var p)
        && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;

    /// <summary>Anonyme Zuschauer schicken gar keine user_id mit.</summary>
    private static bool? Angemeldet(JsonElement eigenschaften)
    {
        if (eigenschaften.ValueKind != JsonValueKind.Object) return null;
        if (!eigenschaften.TryGetProperty("user_id", out var id)) return false;
        return id.ValueKind switch
        {
            JsonValueKind.Number => id.GetInt64() != 0,
            JsonValueKind.String => !string.IsNullOrEmpty(id.GetString()) && id.GetString() != "0",
            _ => false,
        };
    }
}
