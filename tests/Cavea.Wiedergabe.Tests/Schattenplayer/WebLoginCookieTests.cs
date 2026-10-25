using Cavea.Wiedergabe.Schattenplayer;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Schattenplayer;

public sealed class WebLoginCookieTests
{
    [Fact]
    public void Nicht_leeres_auth_token_bedeutet_angemeldet() =>
        Assert.True(WebLoginCookie.IstAngemeldet([KeyValuePair.Create("unique_id", "x"), KeyValuePair.Create("auth-token", "abc")]));

    [Fact]
    public void Leeres_auth_token_bedeutet_abgemeldet() =>
        Assert.False(WebLoginCookie.IstAngemeldet([KeyValuePair.Create("auth-token", "")]));

    [Fact]
    public void Ohne_Cookies_abgemeldet() => Assert.False(WebLoginCookie.IstAngemeldet([]));
}
