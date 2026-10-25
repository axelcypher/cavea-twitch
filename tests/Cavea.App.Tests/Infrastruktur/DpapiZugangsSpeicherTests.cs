using System.Text;
using Cavea.App.Infrastruktur;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cavea.App.Tests.Infrastruktur;

public sealed class DpapiZugangsSpeicherTests : IDisposable
{
    private static readonly TwitchZugang Zugang = new(
        "geheimes-zugriffstoken",
        "geheimes-aktualisierungstoken",
        new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero),
        ["chat:read", "chat:edit"],
        "12345",
        "zuschauer",
        "Zuschauer");

    private readonly string _ordner = Path.Combine(Path.GetTempPath(), "cavea-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_ordner))
            Directory.Delete(_ordner, recursive: true);
    }

    [Fact]
    public async Task Speichern_und_Laden_ergibt_denselben_Zugang()
    {
        using var speicher = Speicher();

        await speicher.SpeichernAsync(Zugang, TestContext.Current.CancellationToken);
        var geladen = await speicher.LadenAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(geladen);
        Assert.Equal(Zugang.ZugriffsToken, geladen.ZugriffsToken);
        Assert.Equal(Zugang.AktualisierungsToken, geladen.AktualisierungsToken);
        Assert.Equal(Zugang.LaeuftAb, geladen.LaeuftAb);
        Assert.Equal(Zugang.Berechtigungen, geladen.Berechtigungen);
        Assert.Equal((Zugang.NutzerId, Zugang.Login, Zugang.Anzeigename), (geladen.NutzerId, geladen.Login, geladen.Anzeigename));
    }

    [Fact]
    public async Task Die_Datei_enthaelt_kein_Token_im_Klartext_und_keine_Reste()
    {
        using var speicher = Speicher();

        await speicher.SpeichernAsync(Zugang, TestContext.Current.CancellationToken);

        var inhalt = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(Datei, TestContext.Current.CancellationToken));
        Assert.DoesNotContain("geheimes", inhalt, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(_ordner));
    }

    [Fact]
    public async Task Ueberschreiben_ersetzt_den_alten_Zugang()
    {
        using var speicher = Speicher();
        await speicher.SpeichernAsync(Zugang, TestContext.Current.CancellationToken);

        await speicher.SpeichernAsync(Zugang with { ZugriffsToken = "neu" }, TestContext.Current.CancellationToken);

        Assert.Equal("neu", (await speicher.LadenAsync(TestContext.Current.CancellationToken))!.ZugriffsToken);
    }

    [Fact]
    public async Task Null_loescht_den_gespeicherten_Zugang()
    {
        using var speicher = Speicher();
        await speicher.SpeichernAsync(Zugang, TestContext.Current.CancellationToken);

        await speicher.SpeichernAsync(null, TestContext.Current.CancellationToken);

        Assert.False(File.Exists(Datei));
        Assert.Null(await speicher.LadenAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Ohne_Datei_gibt_es_keinen_Zugang()
    {
        using var speicher = Speicher();

        Assert.Null(await speicher.LadenAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Beschaedigte_Datei_wird_verworfen()
    {
        Directory.CreateDirectory(_ordner);
        await File.WriteAllBytesAsync(Datei, [1, 2, 3, 4, 5], TestContext.Current.CancellationToken);
        using var speicher = Speicher();

        Assert.Null(await speicher.LadenAsync(TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Datei));
    }

    [Fact]
    public void ToString_des_Speicherformats_enthaelt_keine_Tokens() =>
        Assert.DoesNotContain("geheimes", ZugangsDatei.Aus(Zugang).ToString(), StringComparison.Ordinal);

    private string Datei => Path.Combine(_ordner, "zugang.bin");

    private DpapiZugangsSpeicher Speicher() => new(Datei, NullLogger<DpapiZugangsSpeicher>.Instance);
}
