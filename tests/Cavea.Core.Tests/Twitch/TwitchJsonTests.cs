using System.Text.Json;
using Cavea.Core.Twitch;
using Xunit;

namespace Cavea.Core.Tests.Twitch;

public sealed class TwitchJsonTests
{
    [Theory]
    [InlineData("""{"access_token":"a","scope":["chat:read","chat:edit"]}""")]
    [InlineData("""{"access_token":"a","scope":"chat:read chat:edit"}""")]
    public void Berechtigungen_als_Liste_oder_Text(string json)
    {
        var antwort = JsonSerializer.Deserialize(json, TwitchJson.Default.OAuthTokenAntwort)!;

        Assert.Equal(["chat:read", "chat:edit"], antwort.Berechtigungen);
    }

    [Fact]
    public void Fehlende_Berechtigungen_sind_null()
    {
        var antwort = JsonSerializer.Deserialize("""{"access_token":"a","scope":null}""", TwitchJson.Default.OAuthTokenAntwort)!;

        Assert.Null(antwort.Berechtigungen);
    }

    [Fact]
    public void Unerwarteter_Berechtigungswert_ist_Fehler() =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("""{"scope":5}""", TwitchJson.Default.OAuthTokenAntwort));

    [Theory]
    [InlineData("2023-07-19T14:56:51.634234626Z", 2023, 7, 19, 14, 56, 51, 6342346)]
    [InlineData("2022-05-24T22:22:08Z", 2022, 5, 24, 22, 22, 8, 0)]
    [InlineData("2020-11-10T20:08:46.123Z", 2020, 11, 10, 20, 8, 46, 1230000)]
    public void Zeitstempel_mit_bis_zu_neun_Nachkommastellen(string text, int jahr, int monat, int tag, int stunde, int minute, int sekunde, long ticks)
    {
        var erwartet = new DateTimeOffset(jahr, monat, tag, stunde, minute, sekunde, TimeSpan.Zero).AddTicks(ticks);

        Assert.Equal(erwartet, Zeitstempel.Lesen(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("gestern")]
    public void Unlesbare_Zeitstempel_sind_null(string? text) => Assert.Null(Zeitstempel.Lesen(text));

    [Fact]
    public void Unix_Millisekunden_aus_Irc()
    {
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1642696567751), Zeitstempel.AusUnixMillisekunden("1642696567751"));
        Assert.Null(Zeitstempel.AusUnixMillisekunden("-5"));
        Assert.Null(Zeitstempel.AusUnixMillisekunden(null));
    }
}
