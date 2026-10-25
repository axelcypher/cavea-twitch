using System.Runtime.InteropServices;
using System.Text.Json;
using Cavea.Core.Gemeinsam;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>
/// Liest über das DevTools-Protokoll mit, welche Tracking-Ereignisse die Kanalseite an Twitch schickt, und meldet
/// jedes <c>minute-watched</c> des eigenen Kanals. Die Auswertung selbst steckt in <see cref="MitschnittAuswertung"/>;
/// hier bleibt nur der Verkehr mit WebView2.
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
            var anfrage = MitschnittAuswertung.PostAnfrageLesen(e.ParameterObjectAsJson);
            if (anfrage is null || !MitschnittAuswertung.NeuGesehen(anfrage.AnfrageId, _gesehen, _gesehenReihenfolge, GemerkteAnfragen))
                return;

            var rumpf = anfrage.Rumpf;
            if (rumpf is null && anfrage.RumpfNachladbar)
                rumpf = await RumpfNachladenAsync(e.SessionId, anfrage.AnfrageId);
            if (rumpf is null || _freigegeben)
                return;

            var minuten = MitschnittAuswertung.MinutenAuswerten(rumpf, _kanalId);
            foreach (var fremde in minuten.Fremde)
                _logger.LogDebug("minute-watched eines fremden Players (channel_id {Fremd}) auf der Seite von {Kanal} übergangen.", fremde.KanalId, _kanalId);
            foreach (var minute in minuten.Eigene)
            {
                _logger.LogDebug(
                    "minute-watched für {Kanal}: minutes_logged={Minuten}, angemeldet={Angemeldet}, player={Player}.",
                    _kanalId, minute.MinutenGezaehlt, minute.Angemeldet, minute.Player);
                Ereignisse.Ausloesen(MinuteGezaehlt, this, minute, _logger);
            }
        }
        catch (Exception ex)
        {
            // async void: Nichts darf hier entkommen, sonst stürzt die App ab.
            _logger.LogWarning(ex, "Eine Anfrage der Kanalseite ({Kanal}) ließ sich nicht auswerten.", _kanalId);
        }
    }

    private async Task<string?> RumpfNachladenAsync(string? sitzung, string anfrageId)
    {
        var parameter = JsonSerializer.Serialize(new Dictionary<string, string> { ["requestId"] = anfrageId });
        try
        {
            var antwort = string.IsNullOrEmpty(sitzung)
                ? await _web.CallDevToolsProtocolMethodAsync("Network.getRequestPostData", parameter)
                : await _web.CallDevToolsProtocolMethodForSessionAsync(sitzung, "Network.getRequestPostData", parameter);
            return MitschnittAuswertung.NachgeladenerRumpf(antwort);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
        {
            // Beacons sind beim Nachfragen oft schon verschickt und nicht mehr abrufbar.
            return null;
        }
    }
}
