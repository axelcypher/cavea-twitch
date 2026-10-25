using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>
/// Liest über das DevTools-Protokoll mit, welche Tracking-Ereignisse die Kanalseite an Twitch schickt, und meldet
/// jedes <c>minute-watched</c> des eigenen Kanals. Ereignisse anderer Player (andere <c>channel_id</c>) zählen nicht.
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden; <see cref="MinuteGezaehlt"/> kommt dort.</remarks>
internal sealed class TrackingMitschnitt : IDisposable
{
    // Wie viele Anfrage-IDs zum Erkennen von Doppelmeldungen gemerkt werden.
    private const int GemerkteAnfragen = 512;

    // Rümpfe bis zu dieser Größe liefert Chromium gleich mit, ohne Nachfrage per Network.getRequestPostData.
    private const string NetzwerkParameter = """{"maxPostDataSize":65536}""";

    private readonly CoreWebView2 _web;
    private readonly string _kanalId;
    private readonly ILogger _logger;
    private readonly CoreWebView2DevToolsProtocolEventReceiver _anfragen;
    private readonly CoreWebView2DevToolsProtocolEventReceiver _ziele;
    private readonly HashSet<string> _gesehen = new(StringComparer.Ordinal);
    private readonly Queue<string> _gesehenReihenfolge = new();
    private bool _freigegeben;

    public TrackingMitschnitt(CoreWebView2 web, string kanalId, ILogger logger)
    {
        _web = web;
        _kanalId = kanalId;
        _logger = logger;
        _anfragen = web.GetDevToolsProtocolEventReceiver("Network.requestWillBeSent");
        _ziele = web.GetDevToolsProtocolEventReceiver("Target.attachedToTarget");
    }

    public event EventHandler<MinuteWatched>? MinuteGezaehlt;

    public async Task StartenAsync()
    {
        _anfragen.DevToolsProtocolEventReceived += AnfrageGesehen;
        _ziele.DevToolsProtocolEventReceived += ZielAngehaengt;
        await _web.CallDevToolsProtocolMethodAsync("Network.enable", NetzwerkParameter);

        // Worker und eingebettete Frames schicken ihre Anfragen in eigenen DevTools-Sitzungen.
        await _web.CallDevToolsProtocolMethodAsync(
            "Target.setAutoAttach", """{"autoAttach":true,"waitForDebuggerOnStart":false,"flatten":true}""");
    }

    public void Dispose()
    {
        _freigegeben = true;
        _anfragen.DevToolsProtocolEventReceived -= AnfrageGesehen;
        _ziele.DevToolsProtocolEventReceived -= ZielAngehaengt;
    }

    private async void ZielAngehaengt(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var dokument = JsonDocument.Parse(e.ParameterObjectAsJson);
            var sitzung = dokument.RootElement.GetProperty("sessionId").GetString();
            if (!_freigegeben && !string.IsNullOrEmpty(sitzung))
                await _web.CallDevToolsProtocolMethodForSessionAsync(sitzung, "Network.enable", NetzwerkParameter);
        }
        catch (Exception ex)
        {
            // async void: Nichts darf hier entkommen. Kurzlebige Ziele sind oft schon wieder weg.
            _logger.LogDebug(ex, "Mitlesen in einem Unterziel der Kanalseite ({Kanal}) nicht möglich.", _kanalId);
        }
    }

    private async void AnfrageGesehen(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var dokument = JsonDocument.Parse(e.ParameterObjectAsJson);
            var wurzel = dokument.RootElement;
            var anfrage = wurzel.GetProperty("request");
            if (anfrage.GetProperty("method").GetString() != "POST")
                return;

            var anfrageId = wurzel.GetProperty("requestId").GetString();
            if (anfrageId is null || !NeuGesehen(anfrageId))
                return;

            var rumpf = Rumpf(anfrage);
            if (rumpf is null && anfrage.TryGetProperty("hasPostData", out var hat) && hat.ValueKind == JsonValueKind.True)
                rumpf = await RumpfNachladenAsync(e.SessionId, anfrageId);
            if (rumpf is null || _freigegeben)
                return;

            var klartext = Spade.Entschluesseln(rumpf);
            if (klartext is null)
                return;

            foreach (var minute in Spade.MinuteWatchedLesen(klartext))
            {
                if (!string.Equals(minute.KanalId, _kanalId, StringComparison.Ordinal))
                {
                    _logger.LogDebug("minute-watched eines fremden Players (channel_id {Fremd}) auf der Seite von {Kanal} übergangen.", minute.KanalId, _kanalId);
                    continue;
                }

                _logger.LogDebug(
                    "minute-watched für {Kanal}: minutes_logged={Minuten}, angemeldet={Angemeldet}, player={Player}.",
                    _kanalId, minute.MinutenGezaehlt, minute.Angemeldet, minute.Player);
                MinuteGezaehlt?.Invoke(this, minute);
            }
        }
        catch (Exception ex)
        {
            // async void: Nichts darf hier entkommen, sonst stürzt die App ab.
            _logger.LogWarning(ex, "Eine Anfrage der Kanalseite ({Kanal}) ließ sich nicht auswerten.", _kanalId);
        }
    }

    private bool NeuGesehen(string anfrageId)
    {
        if (!_gesehen.Add(anfrageId))
            return false;
        _gesehenReihenfolge.Enqueue(anfrageId);
        if (_gesehenReihenfolge.Count > GemerkteAnfragen)
            _gesehen.Remove(_gesehenReihenfolge.Dequeue());
        return true;
    }

    private static string? Rumpf(JsonElement anfrage)
    {
        if (anfrage.TryGetProperty("postData", out var daten) && daten.ValueKind == JsonValueKind.String)
            return daten.GetString();

        if (anfrage.TryGetProperty("postDataEntries", out var eintraege) && eintraege.ValueKind == JsonValueKind.Array)
        {
            var bytes = new List<byte>();
            foreach (var eintrag in eintraege.EnumerateArray())
            {
                if (eintrag.TryGetProperty("bytes", out var teil) && teil.GetString() is { } base64)
                    bytes.AddRange(Convert.FromBase64String(base64));
            }

            return Encoding.UTF8.GetString([.. bytes]);
        }

        return null;
    }

    private async Task<string?> RumpfNachladenAsync(string? sitzung, string anfrageId)
    {
        var parameter = JsonSerializer.Serialize(new Dictionary<string, string> { ["requestId"] = anfrageId });
        try
        {
            var antwort = string.IsNullOrEmpty(sitzung)
                ? await _web.CallDevToolsProtocolMethodAsync("Network.getRequestPostData", parameter)
                : await _web.CallDevToolsProtocolMethodForSessionAsync(sitzung, "Network.getRequestPostData", parameter);
            using var dokument = JsonDocument.Parse(antwort);
            var daten = dokument.RootElement.GetProperty("postData").GetString();
            var istBase64 = dokument.RootElement.TryGetProperty("base64Encoded", out var b) && b.ValueKind == JsonValueKind.True;
            return istBase64 && daten is not null ? Encoding.UTF8.GetString(Convert.FromBase64String(daten)) : daten;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or JsonException or KeyNotFoundException or FormatException)
        {
            // Beacons sind beim Nachfragen oft schon verschickt und nicht mehr abrufbar.
            return null;
        }
    }
}
