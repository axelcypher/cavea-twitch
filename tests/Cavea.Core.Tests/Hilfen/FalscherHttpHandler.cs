using System.Net;
using System.Text;
using NSubstitute;

namespace Cavea.Core.Tests.Hilfen;

/// <summary>Eine aufgezeichnete Anfrage samt Körper (der Körper ist nach dem Senden nicht mehr lesbar).</summary>
internal sealed record AufgezeichneteAnfrage(HttpMethod Methode, Uri Adresse, string? Autorisierung, string? ClientId, string Koerper)
{
    public string Pfad => Adresse.AbsolutePath;

    /// <summary>Werte eines Abfrageparameters in Reihenfolge.</summary>
    public IReadOnlyList<string> Parameter(string name) =>
        Adresse.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(teil => teil.Split('=', 2))
            .Where(teil => teil[0] == name)
            .Select(teil => Uri.UnescapeDataString(teil.Length > 1 ? teil[1] : ""))
            .ToList();

    /// <summary>Felder eines form-urlencoded-Körpers.</summary>
    public IReadOnlyDictionary<string, string> Formular() =>
        Koerper.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(teil => teil.Split('=', 2))
            .ToDictionary(teil => Uri.UnescapeDataString(teil[0]), teil => Uri.UnescapeDataString((teil.Length > 1 ? teil[1] : "").Replace('+', ' ')));
}

/// <summary>HttpMessageHandler ohne Netz: beantwortet Anfragen über eine Funktion und zeichnet sie auf.</summary>
internal sealed class FalscherHttpHandler : HttpMessageHandler
{
    private readonly Func<AufgezeichneteAnfrage, HttpResponseMessage> _antworten;
    private readonly Lock _sperre = new();
    private readonly List<AufgezeichneteAnfrage> _anfragen = [];
    private readonly Signal _aenderung = new();

    public FalscherHttpHandler(Func<AufgezeichneteAnfrage, HttpResponseMessage> antworten) => _antworten = antworten;

    public IReadOnlyList<AufgezeichneteAnfrage> Anfragen
    {
        get
        {
            lock (_sperre)
                return [.. _anfragen];
        }
    }

    /// <summary>Wartet, bis die aufgezeichneten Anfragen <paramref name="bedingung"/> erfüllen.</summary>
    public Task AnfragenAsync(Func<IReadOnlyList<AufgezeichneteAnfrage>, bool> bedingung, string beschreibung) =>
        _aenderung.BisAsync(() => bedingung(Anfragen), beschreibung);

    /// <summary>Wird vor dem Beantworten erwartet, etwa um parallele Anfragen zu erzwingen.</summary>
    public Func<Task>? VorDerAntwort { get; set; }

    /// <summary>Eine Fabrik, deren Clients alle über diesen Handler laufen.</summary>
    public IHttpClientFactory AlsFabrik()
    {
        var fabrik = Substitute.For<IHttpClientFactory>();
        fabrik.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(this, disposeHandler: false));
        return fabrik;
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Leer(HttpStatusCode status) => new(status);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var koerper = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var anfrage = new AufgezeichneteAnfrage(
            request.Method,
            request.RequestUri!,
            request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues("Client-Id", out var werte) ? werte.Single() : null,
            koerper);
        lock (_sperre)
            _anfragen.Add(anfrage);
        _aenderung.Melden();

        if (VorDerAntwort is { } vorher)
            await vorher();
        cancellationToken.ThrowIfCancellationRequested();
        return _antworten(anfrage);
    }
}
