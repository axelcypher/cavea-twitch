using Cavea.Core.Anmeldedaten;
using Cavea.Core.Tests.Yamtrack;
using Cavea.Core.Yamtrack;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Anmeldedaten;

public sealed class ZugangsvorgabenTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Laden_liest_die_drei_Eintraege_und_bereinigt_sie()
    {
        var anmeldedaten = Substitute.For<IAnmeldedaten>();
        anmeldedaten.Lesen("cavea/twitch/clientid").Returns("  abc123 ");
        anmeldedaten.Lesen("cavea/yamtrack-plus/url").Returns("https://yamtrack.example.org");
        anmeldedaten.Lesen("cavea/yamtrack-plus/apitoken").Returns("   ");

        var vorgaben = Zugangsvorgaben.Laden(anmeldedaten, NullLogger.Instance);

        Assert.Equal("abc123", vorgaben.TwitchClientId);
        Assert.Equal("https://yamtrack.example.org", vorgaben.YamtrackAdresse);
        Assert.Null(vorgaben.YamtrackToken);
    }

    [Fact]
    public void ToString_nennt_nur_die_Namen_der_Eintraege_nie_die_Werte()
    {
        var vorgaben = new Zugangsvorgaben("geheime-id", null, "geheimes-token");

        Assert.Equal("cavea/twitch/clientid, cavea/yamtrack-plus/apitoken", vorgaben.ToString());
        Assert.Equal("keine", Zugangsvorgaben.Keine.ToString());
    }

    [Fact]
    public async Task Ein_vorgegebenes_Token_gilt_und_der_eigene_Speicher_bleibt_unberuehrt()
    {
        var speicher = new SpeicherTokenSpeicher("eigenes");
        var mitVorgabe = new YamtrackTokenMitVorgabe(new Zugangsvorgaben(null, null, "vorgabe"), speicher);

        Assert.Equal("vorgabe", await mitVorgabe.LadenAsync(Ct));
        await mitVorgabe.SpeichernAsync("anderes", Ct);
        await mitVorgabe.SpeichernAsync(null, Ct);

        Assert.Equal("eigenes", speicher.Token);
        Assert.Equal("vorgabe", await mitVorgabe.LadenAsync(Ct));
    }

    [Fact]
    public async Task Ohne_Vorgabe_reicht_der_Token_Speicher_alles_durch()
    {
        var speicher = new SpeicherTokenSpeicher("eigenes");
        var mitVorgabe = new YamtrackTokenMitVorgabe(Zugangsvorgaben.Keine, speicher);

        Assert.Equal("eigenes", await mitVorgabe.LadenAsync(Ct));
        await mitVorgabe.SpeichernAsync("neu", Ct);

        Assert.Equal("neu", speicher.Token);
    }
}
