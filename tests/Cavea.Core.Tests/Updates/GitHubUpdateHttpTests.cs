using System.Net;
using Cavea.Core.Updates;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Updates;

/// <summary>Der Zugang zu GitHub: Kopfzeilen, Token nur an api.github.com, selbst verfolgte Umleitung.</summary>
public sealed class GitHubUpdateHttpTests
{
    private const string Asset = UpdateQuelle.AssetApiPraefix + "4711";
    private const string Speicher = "https://objects.githubusercontent.com/github-production-release-asset/4711?sig=abc";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Die_Liste_wird_mit_Kopfzeilen_ETag_und_Token_abgefragt()
    {
        var handler = new Handler(_ =>
        {
            var antwort = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") };
            antwort.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"etag-2\"");
            return antwort;
        });
        var antwort = await Http(handler).AbrufenAsync(new UpdateAnfrage(UpdateQuelle.ReleasesApi, 1000, "geheim", "\"etag-1\""), Ct);

        Assert.Equal((200, "\"etag-2\"", "[]"), (antwort.Status, antwort.ETag, System.Text.Encoding.UTF8.GetString(antwort.Inhalt)));
        var anfrage = Assert.Single(handler.Anfragen);
        Assert.Equal(UpdateQuelle.ReleasesApi, anfrage.Adresse);
        Assert.Equal("application/vnd.github+json", anfrage.Accept);
        Assert.Equal("2022-11-28", anfrage.ApiVersion);
        Assert.Equal("\"etag-1\"", anfrage.IfNoneMatch);
        Assert.Equal("Bearer geheim", anfrage.Autorisierung);
    }

    [Fact]
    public async Task Ohne_Token_geht_die_Anfrage_ohne_Anmeldung()
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.NotModified));
        var antwort = await Http(handler).AbrufenAsync(new UpdateAnfrage(UpdateQuelle.ReleasesApi, 1000, null), Ct);
        Assert.Equal(304, antwort.Status);
        Assert.Empty(antwort.Inhalt);
        Assert.Null(Assert.Single(handler.Anfragen).Autorisierung);
    }

    [Fact]
    public async Task Ein_Asset_folgt_der_Umleitung_ohne_Token()
    {
        var handler = new Handler(a => a.Adresse == Asset
            ? Umleitung(Speicher)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[300_000]) });
        var fortschritt = new List<(long, long?)>();
        var antwort = await Http(handler).LadenAsync(new UpdateAnfrage(Asset, 1_000_000, "geheim"), TimeSpan.FromMinutes(15), (g, s) => fortschritt.Add((g, s)), Ct);

        Assert.Equal((200, 300_000), (antwort.Status, antwort.Inhalt.Length));
        Assert.Equal(2, handler.Anfragen.Count);
        var (api, speicher) = (handler.Anfragen[0], handler.Anfragen[1]);
        Assert.Equal(("application/octet-stream", "Bearer geheim"), (api.Accept, api.Autorisierung));
        Assert.Equal(Speicher, speicher.Adresse);
        Assert.Null(speicher.Autorisierung);
        Assert.Equal("application/octet-stream", speicher.Accept);
        Assert.Equal((300_000L, (long?)300_000), fortschritt[^1]);
    }

    [Theory]
    [InlineData("https://boese.example/datei")]
    [InlineData("http://objects.githubusercontent.com/datei")]
    [InlineData("https://objects.githubusercontent.com.boese.example/datei")]
    [InlineData("https://api.github.com/anderswo")]
    public async Task Fremden_Umleitungen_wird_nicht_gefolgt(string ziel)
    {
        var handler = new Handler(_ => Umleitung(ziel));
        var fehler = await Assert.ThrowsAsync<UpdateFehler>(() =>
            Http(handler).LadenAsync(new UpdateAnfrage(Asset, 1000, "geheim"), TimeSpan.FromMinutes(1), (_, _) => { }, Ct));
        Assert.Contains("unerwarteten Host", fehler.Message, StringComparison.Ordinal);
        Assert.Single(handler.Anfragen);
    }

    [Fact]
    public async Task Eine_zweite_Umleitung_wird_abgelehnt()
    {
        var handler = new Handler(_ => Umleitung(Speicher));
        var fehler = await Assert.ThrowsAsync<UpdateFehler>(() =>
            Http(handler).LadenAsync(new UpdateAnfrage(Asset, 1000, null), TimeSpan.FromMinutes(1), (_, _) => { }, Ct));
        Assert.Contains("erneut", fehler.Message, StringComparison.Ordinal);
        Assert.Equal(2, handler.Anfragen.Count);
    }

    [Fact]
    public async Task Zu_grosse_Antworten_werden_abgelehnt()
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[2000]) });
        await Assert.ThrowsAsync<UpdateFehler>(() =>
            Http(handler).LadenAsync(new UpdateAnfrage(Asset, 1000, null), TimeSpan.FromMinutes(1), (_, _) => { }, Ct));
        await Assert.ThrowsAsync<UpdateFehler>(() => Http(handler).AbrufenAsync(new UpdateAnfrage(UpdateQuelle.ReleasesApi, 1000, null), Ct));
    }

    [Theory]
    [InlineData("https://objects.githubusercontent.com/x")]
    [InlineData("http://api.github.com/repos/axelcypher/cavea-twitch/releases")]
    [InlineData("https://api.github.com.boese.example/repos")]
    public async Task Das_Token_geht_nur_an_api_github_com(string adresse)
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        await Assert.ThrowsAsync<UpdateFehler>(() => Http(handler).AbrufenAsync(new UpdateAnfrage(adresse, 1000, "geheim"), Ct));
        await Assert.ThrowsAsync<UpdateFehler>(() =>
            Http(handler).LadenAsync(new UpdateAnfrage(adresse, 1000, "geheim"), TimeSpan.FromMinutes(1), (_, _) => { }, Ct));
        Assert.Empty(handler.Anfragen);
    }

    [Fact]
    public async Task Netzfehler_werden_zu_verstaendlichen_Meldungen()
    {
        var handler = new Handler(_ => throw new HttpRequestException("Host nicht gefunden"));
        var fehler = await Assert.ThrowsAsync<UpdateFehler>(() => Http(handler).AbrufenAsync(new UpdateAnfrage(UpdateQuelle.ReleasesApi, 1000, null), Ct));
        Assert.Contains("nicht erreichbar", fehler.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Das_Token_steht_nicht_in_der_Textform_der_Anfrage()
    {
        var anfrage = new UpdateAnfrage(Asset, 1, "github_pat_geheim");
        Assert.Equal(Asset, anfrage.ToString());
    }

    private static HttpResponseMessage Umleitung(string ziel)
    {
        var antwort = new HttpResponseMessage(HttpStatusCode.Found);
        antwort.Headers.Location = new Uri(ziel);
        return antwort;
    }

    private static GitHubUpdateHttp Http(Handler handler)
    {
        var fabrik = Substitute.For<IHttpClientFactory>();
        fabrik.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(handler, disposeHandler: false));
        return new GitHubUpdateHttp(fabrik, new FakeTimeProvider(), NullLogger<GitHubUpdateHttp>.Instance);
    }

    private sealed record Anfrage(string Adresse, string? Autorisierung, string? Accept, string? ApiVersion, string? IfNoneMatch);

    private sealed class Handler(Func<Anfrage, HttpResponseMessage> antworten) : HttpMessageHandler
    {
        public List<Anfrage> Anfragen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            static string? Wert(HttpRequestMessage r, string name) => r.Headers.TryGetValues(name, out var w) ? string.Join(",", w) : null;
            var anfrage = new Anfrage(
                request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString(), Wert(request, "Accept"), Wert(request, "X-GitHub-Api-Version"),
                Wert(request, "If-None-Match"));
            Anfragen.Add(anfrage);
            return Task.FromResult(antworten(anfrage));
        }
    }
}
