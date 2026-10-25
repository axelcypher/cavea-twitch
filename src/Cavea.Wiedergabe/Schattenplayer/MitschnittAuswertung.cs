using System.Text;
using System.Text.Json;

namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>Eine POST-Anfrage aus einer DevTools-Meldung <c>Network.requestWillBeSent</c>.</summary>
/// <param name="Rumpf">Der mitgelieferte Rumpf; null, wenn Chromium ihn nicht mitgeschickt hat.</param>
/// <param name="RumpfNachladbar">Ob sich der fehlende Rumpf per <c>Network.getRequestPostData</c> nachladen lässt.</param>
internal sealed record PostAnfrage(string AnfrageId, string? Rumpf, bool RumpfNachladbar);

/// <summary>Die minute-watched-Ereignisse eines Anfragerumpfs, getrennt nach eigenem Kanal und fremden Playern.</summary>
internal sealed record MinutenAuswertung(IReadOnlyList<MinuteWatched> Eigene, IReadOnlyList<MinuteWatched> Fremde)
{
    public static MinutenAuswertung Keine { get; } = new([], []);
}

/// <summary>
/// Reine Auswertung des DevTools-Mitschnitts für den <see cref="TrackingMitschnitt"/>: Meldungen lesen, Rümpfe
/// dekodieren, Doppelmeldungen erkennen und minute-watched nach <c>channel_id</c> zuordnen.
/// </summary>
internal static class MitschnittAuswertung
{
    /// <summary>Liest eine <c>Network.requestWillBeSent</c>-Meldung (<c>ParameterObjectAsJson</c>).</summary>
    /// <returns>Die POST-Anfrage oder null bei anderen Methoden und unlesbaren Meldungen.</returns>
    public static PostAnfrage? PostAnfrageLesen(string parameterJson)
    {
        ArgumentNullException.ThrowIfNull(parameterJson);
        try
        {
            using var dokument = JsonDocument.Parse(parameterJson);
            var wurzel = dokument.RootElement;
            if (wurzel.ValueKind != JsonValueKind.Object
                || !wurzel.TryGetProperty("request", out var anfrage)
                || anfrage.ValueKind != JsonValueKind.Object
                || !anfrage.TryGetProperty("method", out var methode)
                || methode.ValueKind != JsonValueKind.String
                || methode.GetString() != "POST"
                || !wurzel.TryGetProperty("requestId", out var kennung)
                || kennung.ValueKind != JsonValueKind.String
                || kennung.GetString() is not { Length: > 0 } anfrageId)
            {
                return null;
            }

            var rumpf = Rumpf(anfrage);
            var nachladbar = rumpf is null && anfrage.TryGetProperty("hasPostData", out var hat) && hat.ValueKind == JsonValueKind.True;
            return new PostAnfrage(anfrageId, rumpf, nachladbar);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Rumpf einer Anfrage aus <c>request.postData</c> (Text) oder <c>request.postDataEntries</c> (Teile in Base64).
    /// </summary>
    /// <returns>null, wenn keiner mitgeliefert wurde oder die Teile kein gültiges Base64 sind.</returns>
    public static string? Rumpf(JsonElement anfrage)
    {
        if (anfrage.ValueKind != JsonValueKind.Object)
            return null;
        if (anfrage.TryGetProperty("postData", out var daten) && daten.ValueKind == JsonValueKind.String)
            return daten.GetString();
        if (!anfrage.TryGetProperty("postDataEntries", out var eintraege) || eintraege.ValueKind != JsonValueKind.Array)
            return null;

        try
        {
            var bytes = new List<byte>();
            foreach (var eintrag in eintraege.EnumerateArray())
            {
                if (eintrag.ValueKind == JsonValueKind.Object && eintrag.TryGetProperty("bytes", out var teil) && teil.GetString() is { } base64)
                    bytes.AddRange(Convert.FromBase64String(base64));
            }

            return Encoding.UTF8.GetString([.. bytes]);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Rumpf aus der Antwort auf <c>Network.getRequestPostData</c> (<c>postData</c>, ggf. <c>base64Encoded</c>).</summary>
    /// <returns>null bei unlesbarer Antwort.</returns>
    public static string? NachgeladenerRumpf(string antwortJson)
    {
        ArgumentNullException.ThrowIfNull(antwortJson);
        try
        {
            using var dokument = JsonDocument.Parse(antwortJson);
            var wurzel = dokument.RootElement;
            if (wurzel.ValueKind != JsonValueKind.Object
                || !wurzel.TryGetProperty("postData", out var daten)
                || daten.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var text = daten.GetString()!;
            var istBase64 = wurzel.TryGetProperty("base64Encoded", out var b) && b.ValueKind == JsonValueKind.True;
            return istBase64 ? Encoding.UTF8.GetString(Convert.FromBase64String(text)) : text;
        }
        catch (Exception e) when (e is JsonException or FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Merkt sich die letzten <paramref name="grenze"/> Anfrage-IDs; dieselbe Anfrage kann aus mehreren
    /// DevTools-Sitzungen (Seite, Worker) gemeldet werden und zählt nur einmal.
    /// </summary>
    /// <returns>true beim ersten Auftreten der ID.</returns>
    public static bool NeuGesehen(string anfrageId, HashSet<string> gesehen, Queue<string> reihenfolge, int grenze)
    {
        ArgumentNullException.ThrowIfNull(anfrageId);
        ArgumentNullException.ThrowIfNull(gesehen);
        ArgumentNullException.ThrowIfNull(reihenfolge);
        ArgumentOutOfRangeException.ThrowIfLessThan(grenze, 1);

        if (!gesehen.Add(anfrageId))
            return false;
        reihenfolge.Enqueue(anfrageId);
        while (reihenfolge.Count > grenze)
            gesehen.Remove(reihenfolge.Dequeue());
        return true;
    }

    /// <summary>
    /// Dekodiert einen Anfragerumpf (<see cref="Spade.Entschluesseln"/>) und teilt seine minute-watched nach der
    /// <c>channel_id</c>: Nur der eigene Kanal zählt, Ereignisse fremder Player (andere oder fehlende ID) nicht.
    /// </summary>
    public static MinutenAuswertung MinutenAuswerten(string rumpf, string kanalId)
    {
        ArgumentNullException.ThrowIfNull(rumpf);
        ArgumentException.ThrowIfNullOrEmpty(kanalId);
        if (Spade.Entschluesseln(rumpf) is not { } klartext)
            return MinutenAuswertung.Keine;

        var minuten = Spade.MinuteWatchedLesen(klartext);
        if (minuten.Count == 0)
            return MinutenAuswertung.Keine;

        var eigene = minuten.Where(m => string.Equals(m.KanalId, kanalId, StringComparison.Ordinal)).ToList();
        var fremde = minuten.Where(m => !string.Equals(m.KanalId, kanalId, StringComparison.Ordinal)).ToList();
        return new MinutenAuswertung(eigene, fremde);
    }
}
