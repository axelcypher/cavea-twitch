using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Yamtrack;

/// <summary>Tracker-API von Yamtrack über <see cref="IHttpClientFactory"/>; das Token geht nur in den Authorization-Kopf, nie ins Log.</summary>
internal sealed class YamtrackClient : IYamtrackClient
{
    /// <summary>Name des HttpClients in der <see cref="IHttpClientFactory"/>.</summary>
    public const string HttpClientName = "Yamtrack";

    private readonly IHttpClientFactory _httpFabrik;
    private readonly ILogger<YamtrackClient> _logger;

    public YamtrackClient(IHttpClientFactory httpFabrik, ILogger<YamtrackClient> logger)
    {
        _httpFabrik = httpFabrik;
        _logger = logger;
    }

    public async Task<YamtrackKonto> KontoAbfragenAsync(Uri adresse, string token, CancellationToken ct)
    {
        using var antwort = await SendenAsync(HttpMethod.Get, YamtrackAdresse.Endpunkt(adresse, "me"), inhalt: null, token, ct).ConfigureAwait(false);
        var daten = await LesenAsync(antwort, YamtrackJson.Default.YamtrackMeAntwort, ct).ConfigureAwait(false);
        if (daten is null || daten.ApiVersion <= 0)
            throw new YamtrackFehler(YamtrackFehlerArt.Konfiguration, "Die Antwort sieht nicht nach Yamtrack aus. Bitte die Adresse prüfen.", (int)antwort.StatusCode);
        return new YamtrackKonto(daten.Nutzername ?? string.Empty, daten.ApiVersion, daten.ScrobbleTypen ?? []);
    }

    public async Task ScrobbelnAsync(Uri adresse, string token, ScrobbleBericht bericht, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bericht);
        var inhalt = JsonContent.Create(ScrobbleAnfrage.Aus(bericht), YamtrackJson.Default.ScrobbleAnfrage);
        using var antwort = await SendenAsync(HttpMethod.Post, YamtrackAdresse.Endpunkt(adresse, "scrobble"), inhalt, token, ct).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendenAsync(HttpMethod methode, Uri ziel, HttpContent? inhalt, string token, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        using var anfrage = new HttpRequestMessage(methode, ziel) { Content = inhalt };
        anfrage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        anfrage.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        HttpResponseMessage antwort;
        try
        {
            antwort = await _httpFabrik.CreateClient(HttpClientName).SendAsync(anfrage, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new YamtrackFehler(YamtrackFehlerArt.Voruebergehend, "Yamtrack ist nicht erreichbar.", 0, null, ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new YamtrackFehler(YamtrackFehlerArt.Voruebergehend, "Yamtrack hat nicht rechtzeitig geantwortet.", 0, null, ex);
        }

        if (antwort.IsSuccessStatusCode)
            return antwort;

        using (antwort)
        {
            var fehler = await FehlerAusAntwortAsync(antwort, ct).ConfigureAwait(false);
            _logger.LogWarning("Yamtrack {Methode} {Pfad} scheiterte mit HTTP {Status} ({Code}).", methode, ziel.AbsolutePath, fehler.StatusCode, fehler.Code ?? "-");
            throw fehler;
        }
    }

    private static async Task<T?> LesenAsync<T>(HttpResponseMessage antwort, JsonTypeInfo<T> typ, CancellationToken ct)
        where T : class
    {
        try
        {
            return await antwort.Content.ReadFromJsonAsync(typ, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw new YamtrackFehler(YamtrackFehlerArt.Konfiguration, "Die Antwort sieht nicht nach Yamtrack aus. Bitte die Adresse prüfen.", (int)antwort.StatusCode, null, ex);
        }
    }

    private static async Task<YamtrackFehler> FehlerAusAntwortAsync(HttpResponseMessage antwort, CancellationToken ct)
    {
        var status = (int)antwort.StatusCode;
        YamtrackFehlerAntwort? koerper = null;
        try
        {
            koerper = await antwort.Content.ReadFromJsonAsync(YamtrackJson.Default.YamtrackFehlerAntwort, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            // Kein JSON, etwa eine Fehlerseite eines Proxys: dann zählt nur der Status.
        }

        var code = string.IsNullOrWhiteSpace(koerper?.Code) ? null : koerper.Code.Trim();
        return antwort.StatusCode switch
        {
            HttpStatusCode.Unauthorized => new YamtrackFehler(YamtrackFehlerArt.TokenUngueltig, "Yamtrack hat das Token abgelehnt.", status, code),
            HttpStatusCode.Forbidden when code == "media_type_disabled" =>
                new YamtrackFehler(YamtrackFehlerArt.TwitchDeaktiviert, "Twitch ist in Yamtrack deaktiviert.", status, code),
            HttpStatusCode.Forbidden => new YamtrackFehler(YamtrackFehlerArt.Konfiguration, "Yamtrack verweigert den Zugriff.", status, code),
            HttpStatusCode.NotFound => new YamtrackFehler(YamtrackFehlerArt.Konfiguration, "Unter dieser Adresse gibt es keine Yamtrack-Tracker-API.", status, code),
            HttpStatusCode.MethodNotAllowed => new YamtrackFehler(
                YamtrackFehlerArt.Konfiguration, "Yamtrack hat die Anfrage umgeleitet. Bitte die Adresse mit https:// angeben.", status, code),
            HttpStatusCode.BadRequest => new YamtrackFehler(
                YamtrackFehlerArt.Abgelehnt, $"Yamtrack hat den Bericht abgelehnt ({code ?? "ungültig"}).", status, code),
            HttpStatusCode.TooManyRequests => new YamtrackFehler(YamtrackFehlerArt.Voruebergehend, "Zu viele Anfragen an Yamtrack.", status, code),
            _ when status >= 500 => new YamtrackFehler(YamtrackFehlerArt.Voruebergehend, $"Yamtrack meldet einen Serverfehler (HTTP {status}).", status, code),
            _ => new YamtrackFehler(YamtrackFehlerArt.Voruebergehend, $"Unerwartete Antwort von Yamtrack (HTTP {status}).", status, code),
        };
    }
}
