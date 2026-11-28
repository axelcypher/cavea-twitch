using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Updates;

/// <summary>
/// <see cref="IUpdateHttp"/> über <see cref="IHttpClientFactory"/> (Client <see cref="HttpClientName"/>, ohne
/// automatische Umleitungen). Das Token geht nur in den <c>Authorization</c>-Kopf von Anfragen an
/// <c>api.github.com</c>, nie an den Speicher-Host und nie ins Log.
/// </summary>
public sealed class GitHubUpdateHttp : IUpdateHttp
{
    /// <summary>Name des HttpClients; er darf Umleitungen nicht selbst verfolgen.</summary>
    public const string HttpClientName = "Cavea.Updates";

    /// <summary>Frist für die Release-Liste.</summary>
    private static readonly TimeSpan ListenFrist = TimeSpan.FromSeconds(60);

    private readonly IHttpClientFactory _httpFabrik;
    private readonly TimeProvider _zeit;
    private readonly ILogger<GitHubUpdateHttp> _logger;

    public GitHubUpdateHttp(IHttpClientFactory httpFabrik, TimeProvider zeit, ILogger<GitHubUpdateHttp> logger)
    {
        _httpFabrik = httpFabrik;
        _zeit = zeit;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<UpdateAntwort> AbrufenAsync(UpdateAnfrage anfrage, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        using var frist = new CancellationTokenSource(ListenFrist, _zeit);
        using var verbunden = CancellationTokenSource.CreateLinkedTokenSource(ct, frist.Token);
        using var nachricht = ApiAnfrage(anfrage, "application/vnd.github+json");
        if (anfrage.ETag is { } etag)
            nachricht.Headers.TryAddWithoutValidation("If-None-Match", etag);
        try
        {
            using var antwort = await SendenAsync(nachricht, verbunden.Token).ConfigureAwait(false);
            var inhalt = antwort.StatusCode == HttpStatusCode.OK
                ? await LesenAsync(antwort, anfrage.MaxGroesse, null, verbunden.Token).ConfigureAwait(false)
                : [];
            return new UpdateAntwort((int)antwort.StatusCode, antwort.Headers.ETag?.ToString(), inhalt);
        }
        catch (OperationCanceledException ex) when (frist.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new UpdateFehler("GitHub hat nicht rechtzeitig geantwortet.", ex);
        }
    }

    /// <inheritdoc />
    public async Task<UpdateAntwort> LadenAsync(UpdateAnfrage anfrage, TimeSpan frist, Action<long, long?> fortschritt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        ArgumentNullException.ThrowIfNull(fortschritt);
        using var fristQuelle = new CancellationTokenSource(frist, _zeit);
        using var verbunden = CancellationTokenSource.CreateLinkedTokenSource(ct, fristQuelle.Token);
        try
        {
            using var nachricht = ApiAnfrage(anfrage, "application/octet-stream");
            using var antwort = await SendenAsync(nachricht, verbunden.Token).ConfigureAwait(false);
            if (IstUmleitung(antwort.StatusCode))
                return await UmleitungFolgenAsync(anfrage, antwort, fortschritt, verbunden.Token).ConfigureAwait(false);
            return await AntwortLesenAsync(antwort, anfrage.MaxGroesse, fortschritt, verbunden.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (fristQuelle.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new UpdateFehler($"Das Laden dauerte länger als {frist.TotalMinutes:0} Minuten und wurde abgebrochen.", ex);
        }
    }

    /// <summary>Folgt der Umleitung von GitHub auf den Speicher-Host: nur per HTTPS zu den erlaubten Hosts, ohne Token.</summary>
    private async Task<UpdateAntwort> UmleitungFolgenAsync(UpdateAnfrage anfrage, HttpResponseMessage antwort, Action<long, long?> fortschritt, CancellationToken ct)
    {
        var ziel = antwort.Headers.Location;
        if (ziel is { IsAbsoluteUri: false })
            ziel = new Uri(new Uri(anfrage.Adresse), ziel);
        if (!UpdateQuelle.IstErlaubteUmleitung(ziel))
        {
            _logger.LogWarning("GitHub leitet {Asset} auf einen unerwarteten Host um ({Host}); nicht gefolgt.", anfrage, ziel?.IdnHost ?? "-");
            throw new UpdateFehler($"GitHub leitet auf einen unerwarteten Host um ({ziel?.IdnHost ?? "ohne Ziel"}); die Datei wurde nicht geladen.");
        }

        // Bewusst eine neue Anfrage ohne Authorization: Der Speicher-Host bekommt das Token nie.
        using var weiter = new HttpRequestMessage(HttpMethod.Get, ziel);
        weiter.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        using var zweite = await SendenAsync(weiter, ct).ConfigureAwait(false);
        if (IstUmleitung(zweite.StatusCode))
            throw new UpdateFehler("Der Speicher-Host von GitHub leitet erneut um; die Datei wurde nicht geladen.");
        return await AntwortLesenAsync(zweite, anfrage.MaxGroesse, fortschritt, ct).ConfigureAwait(false);
    }

    private static async Task<UpdateAntwort> AntwortLesenAsync(HttpResponseMessage antwort, long max, Action<long, long?> fortschritt, CancellationToken ct)
    {
        var inhalt = antwort.StatusCode == HttpStatusCode.OK ? await LesenAsync(antwort, max, fortschritt, ct).ConfigureAwait(false) : [];
        return new UpdateAntwort((int)antwort.StatusCode, antwort.Headers.ETag?.ToString(), inhalt);
    }

    private static HttpRequestMessage ApiAnfrage(UpdateAnfrage anfrage, string accept)
    {
        if (!Uri.TryCreate(anfrage.Adresse, UriKind.Absolute, out var adresse) || adresse.Scheme != Uri.UriSchemeHttps
            || !string.Equals(adresse.IdnHost, UpdateQuelle.ApiHost, StringComparison.OrdinalIgnoreCase) || !adresse.IsDefaultPort)
            throw new UpdateFehler($"{anfrage.Adresse} ist keine Adresse der GitHub-API.");

        var nachricht = new HttpRequestMessage(HttpMethod.Get, adresse);
        nachricht.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        nachricht.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        if (anfrage.Token is { } token)
            nachricht.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return nachricht;
    }

    private async Task<HttpResponseMessage> SendenAsync(HttpRequestMessage nachricht, CancellationToken ct)
    {
        try
        {
            return await _httpFabrik.CreateClient(HttpClientName)
                .SendAsync(nachricht, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new UpdateFehler($"GitHub ist nicht erreichbar: {ex.Message}", ex);
        }
    }

    private static bool IstUmleitung(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private static async Task<byte[]> LesenAsync(HttpResponseMessage antwort, long max, Action<long, long?>? fortschritt, CancellationToken ct)
    {
        var laenge = antwort.Content.Headers.ContentLength;
        if (laenge > max)
            throw new UpdateFehler($"Die Antwort ist mit {laenge} Bytes größer als erlaubt ({max} Bytes).");

        try
        {
            var strom = await antwort.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (strom.ConfigureAwait(false))
            {
                using var puffer = new MemoryStream(laenge is > 0 and <= int.MaxValue ? (int)laenge.Value : 0);
                var block = new byte[81920];
                long gelesen = 0;
                int n;
                while ((n = await strom.ReadAsync(block, ct).ConfigureAwait(false)) > 0)
                {
                    gelesen += n;
                    if (gelesen > max)
                        throw new UpdateFehler($"Die Antwort ist größer als erlaubt ({max} Bytes).");
                    puffer.Write(block, 0, n);
                    fortschritt?.Invoke(gelesen, laenge);
                }

                return puffer.ToArray();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new UpdateFehler($"Die Verbindung zu GitHub brach ab: {ex.Message}", ex);
        }
    }
}
