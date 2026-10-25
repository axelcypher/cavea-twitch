using System.Text.Json;
using Cavea.Wiedergabe.Streamlink;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Streamlink;

public sealed class StreamlinkQualitaetenTests
{
    [Fact]
    public void Echter_Mitschnitt_von_hoch_nach_niedrig()
    {
        var qualitaeten = StreamlinkQualitaeten.AusJson(Testdatei("streamlink-8.6.2-json.json"));

        Assert.Equal(["best", "1080p60", "720p60", "480p30", "360p30", "160p30", "audio_only", "worst"], qualitaeten);
    }

    [Fact]
    public void Offline_ergibt_keine_Qualitaeten()
    {
        Assert.Empty(StreamlinkQualitaeten.AusJson(Testdatei("streamlink-8.6.2-json-offline.json")));
    }

    [Theory]
    [InlineData("""{ "streams": {} }""")]
    [InlineData("""{ "streams": null }""")]
    [InlineData("""[]""")]
    [InlineData("""{ "streams": { "best": {}, "worst": {} } }""")]
    public void Ohne_echte_Streams_ist_die_Liste_leer(string json)
    {
        Assert.Empty(StreamlinkQualitaeten.AusJson(json));
    }

    [Fact]
    public void Kein_JSON_wirft()
    {
        Assert.ThrowsAny<JsonException>(() => StreamlinkQualitaeten.AusJson("error: kaputt"));
    }

    [Fact]
    public void Synonyme_nur_wenn_vorhanden()
    {
        Assert.Equal(["720p60", "480p30"], StreamlinkQualitaeten.Ordnen(["480p30", "720p60"]));
        Assert.Equal(["best", "720p60"], StreamlinkQualitaeten.Ordnen(["720p60", "best"]));
    }

    private static string Testdatei(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Testdaten", name));
}
