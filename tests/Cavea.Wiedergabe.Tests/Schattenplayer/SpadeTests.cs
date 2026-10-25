using System.Text;
using Cavea.Wiedergabe.Schattenplayer;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Schattenplayer;

public sealed class SpadeTests
{
    private const string Ereignisse = """
        [
          {"event":"video-play","properties":{"channel_id":"172312401"}},
          {"event":"minute-watched","properties":{"channel_id":"172312401","player":"site","minutes_logged":3,"user_id":12345,"hidden":false}},
          {"event":"minute-watched","properties":{"channel_id":"99","player":"embed","minutes_logged":1}}
        ]
        """;

    [Fact]
    public void Roher_JSON_Rumpf()
    {
        Assert.Equal(Ereignisse, Spade.Entschluesseln(Ereignisse));
    }

    [Fact]
    public void Base64_Rumpf()
    {
        var rumpf = Convert.ToBase64String(Encoding.UTF8.GetBytes(Ereignisse));

        Assert.Equal(Ereignisse, Spade.Entschluesseln(rumpf));
    }

    [Fact]
    public void Formularfeld_data_mit_Base64()
    {
        var rumpf = "data=" + Uri.EscapeDataString(Convert.ToBase64String(Encoding.UTF8.GetBytes(Ereignisse))) + "&ts=1";

        Assert.Equal(Ereignisse, Spade.Entschluesseln(rumpf));
    }

    [Theory]
    [InlineData("""{"query":"{ user { id } }"}""")]
    [InlineData("data=bm9jaCBrZWluIEpTT04%3D")]
    [InlineData("!!!")]
    [InlineData("")]
    public void Andere_Rumpfe_sind_keine_Tracking_Ereignisse(string rumpf)
    {
        Assert.Null(Spade.Entschluesseln(rumpf));
    }

    [Fact]
    public void Liest_alle_minute_watched_mit_Herkunft()
    {
        var minuten = Spade.MinuteWatchedLesen(Ereignisse);

        Assert.Equal(
            [
                new MinuteWatched("172312401", "site", 3, true),
                new MinuteWatched("99", "embed", 1, false),
            ],
            minuten);
    }

    [Fact]
    public void Einzelnes_Ereignis_und_numerische_Kanal_Id()
    {
        var minuten = Spade.MinuteWatchedLesen("""{"event":"minute-watched","properties":{"channel_id":172312401,"user_id":"0"}}""");

        Assert.Equal([new MinuteWatched("172312401", null, null, false)], minuten);
    }

    [Theory]
    [InlineData("""[{"event":"video-play"}]""")]
    [InlineData("""[{"event":"minute-watched-x"}] minute-watched kaputt""")]
    [InlineData("""{"event":["minute-watched"]}""")]
    [InlineData("kein json, aber minute-watched")]
    public void Ohne_gueltiges_minute_watched_leer(string klartext)
    {
        Assert.Empty(Spade.MinuteWatchedLesen(klartext));
    }

    [Fact]
    public void Ohne_Eigenschaften_bleiben_die_Felder_leer()
    {
        Assert.Equal([new MinuteWatched(null, null, null, null)], Spade.MinuteWatchedLesen("""[{"event":"minute-watched"}]"""));
    }
}
