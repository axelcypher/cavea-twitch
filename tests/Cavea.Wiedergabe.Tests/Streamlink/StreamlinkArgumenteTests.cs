using Cavea.Wiedergabe.Streamlink;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Streamlink;

public sealed class StreamlinkArgumenteTests
{
    [Fact]
    public void Wiedergabe_mit_niedriger_Latenz()
    {
        var argumente = StreamlinkArgumente.FuerWiedergabe("nooreax", "720p60,best", niedrigeLatenz: true);

        Assert.Equal(
            [
                "--player-external-http",
                "--player-external-http-interface", "127.0.0.1",
                "--player-external-http-port", "0",
                "--player-external-http-continuous", "no",
                "--loglevel", "info",
                "--logformat", "[{name}][{levelname}] {message}",
                "--hls-live-edge", "2",
                "--twitch-low-latency",
                "https://www.twitch.tv/nooreax",
                "720p60,best",
            ],
            argumente);
    }

    [Fact]
    public void Wiedergabe_ohne_niedrige_Latenz()
    {
        var argumente = StreamlinkArgumente.FuerWiedergabe("Papaplatte", " best ", niedrigeLatenz: false);

        Assert.DoesNotContain("--twitch-low-latency", argumente);
        Assert.Equal("3", argumente[argumente.ToList().IndexOf("--hls-live-edge") + 1]);
        Assert.Equal(["https://www.twitch.tv/papaplatte", "best"], argumente.TakeLast(2));
    }

    [Fact]
    public void Qualitaeten_per_JSON()
    {
        Assert.Equal(["--json", "https://www.twitch.tv/nooreax"], StreamlinkArgumente.FuerQualitaeten("nooreax"));
    }

    [Theory]
    [InlineData("best")]
    [InlineData("1080p60")]
    [InlineData("audio_only")]
    [InlineData("720p60,480p30,best")]
    [InlineData("best-unfiltered")]
    [InlineData("_intern")]
    [InlineData("1080p60+")]
    public void Gueltige_Qualitaeten(string qualitaet)
    {
        Assert.Equal(qualitaet, StreamlinkArgumente.QualitaetPruefen(qualitaet));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("720p 60")]
    [InlineData("best,")]
    [InlineData(",best")]
    [InlineData("best\" --player calc")]
    [InlineData("best;rm")]
    [InlineData("-v")]
    [InlineData("--json")]
    [InlineData("-best")]
    [InlineData("720p60,-v")]
    [InlineData("best,--player-verbose")]
    public void Ungueltige_Qualitaeten(string qualitaet)
    {
        Assert.Throws<ArgumentException>(() => StreamlinkArgumente.QualitaetPruefen(qualitaet));
    }

    [Theory]
    [InlineData("")]
    [InlineData("twitch.tv/nooreax")]
    [InlineData("noo reax")]
    [InlineData("--player-args")]
    [InlineData("ein_viel_zu_langer_login_name_x")]
    public void Ungueltige_Logins(string login)
    {
        Assert.Throws<ArgumentException>(() => StreamlinkArgumente.FuerWiedergabe(login, "best", niedrigeLatenz: false));
    }
}
