using Xunit;

namespace Cavea.Wiedergabe.Tests;

public sealed class HilfsklassenTests
{
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 5)]
    [InlineData(3, 10)]
    [InlineData(4, 20)]
    [InlineData(5, 30)]
    [InlineData(6, 30)]
    [InlineData(1000, 30)]
    public void Wachsender_Abstand_bis_30_Sekunden(int fehlschlag, int sekunden)
    {
        Assert.Equal(TimeSpan.FromSeconds(sekunden), WachsenderAbstand.Fuer(fehlschlag));
        Assert.True(WachsenderAbstand.Fuer(fehlschlag) <= WachsenderAbstand.Hoechstens);
    }

    [Fact]
    public void Wachsender_Abstand_beginnt_beim_ersten_Fehlschlag()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WachsenderAbstand.Fuer(0));
    }

    [Theory]
    [InlineData("nooreax", "https://www.twitch.tv/nooreax")]
    [InlineData("Papaplatte", "https://www.twitch.tv/papaplatte")]
    [InlineData("a_b_1", "https://www.twitch.tv/a_b_1")]
    public void Kanalseite(string login, string adresse)
    {
        Assert.Equal(adresse, TwitchAdressen.Kanalseite(login));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nooreax/videos")]
    [InlineData("nooreax?x=1")]
    [InlineData("ä")]
    public void Kanalseite_nur_fuer_gueltige_Logins(string login)
    {
        Assert.Throws<ArgumentException>(() => TwitchAdressen.Kanalseite(login));
    }
}
