using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Cavea.Core.Tests.Hilfen;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Kanaele;

public sealed class KanalAufloeserTests
{
    private readonly IHelixClient _helix = Substitute.For<IHelixClient>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("papaplatte", "papaplatte")]
    [InlineData("  PapaPlatte  ", "papaplatte")]
    [InlineData("@papaplatte", "papaplatte")]
    [InlineData("twitch.tv/papaplatte", "papaplatte")]
    [InlineData("www.twitch.tv/papaplatte", "papaplatte")]
    [InlineData("https://www.twitch.tv/papaplatte", "papaplatte")]
    [InlineData("https://www.twitch.tv/papaplatte/videos?filter=archives", "papaplatte")]
    [InlineData("http://twitch.tv/Papa_Platte/", "papa_platte")]
    [InlineData("https://m.twitch.tv/papaplatte", "papaplatte")]
    [InlineData("https://www.twitch.tv/popout/papaplatte/chat?popout=", "papaplatte")]
    [InlineData("TWITCH.TV/x", "x")]
    [InlineData("abcdefghijklmnopqrstuvwxy", "abcdefghijklmnopqrstuvwxy")]
    public void Gueltige_Eingaben(string eingabe, string login) => Assert.Equal(login, KanalAufloeser.LoginAusEingabe(eingabe));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("@")]
    [InlineData("papa platte")]
    [InlineData("papa-platte")]
    [InlineData("abcdefghijklmnopqrstuvwxyz")]
    [InlineData("twitch.tv/")]
    [InlineData("https://www.twitch.tv")]
    [InlineData("https://www.youtube.com/papaplatte")]
    [InlineData("https://nichttwitch.tv/papaplatte")]
    [InlineData("ftp://twitch.tv/papaplatte")]
    [InlineData("ümlaut")]
    public void Ungueltige_Eingaben(string? eingabe) => Assert.Null(KanalAufloeser.LoginAusEingabe(eingabe));

    [Fact]
    public async Task Aufloesen_ueber_Helix()
    {
        _helix.NutzerNachLoginAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns([new TwitchNutzer("50985620", "papaplatte", "Papaplatte", null, TestWerte.Start, null, "partner")]);
        var aufloeser = new KanalAufloeser(_helix);

        var kanal = await aufloeser.AufloesenAsync("https://www.twitch.tv/PapaPlatte", Ct);

        Assert.Equal(new Kanal("50985620", "papaplatte", "Papaplatte"), kanal);
        await _helix.Received(1).NutzerNachLoginAsync(Arg.Is<IEnumerable<string>>(l => l.Single() == "papaplatte"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Unbekannter_Login_ergibt_null()
    {
        _helix.NutzerNachLoginAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()).Returns([]);

        Assert.Null(await new KanalAufloeser(_helix).AufloesenAsync("gibtsnicht", Ct));
    }

    [Fact]
    public async Task Ungueltige_Eingabe_fragt_Twitch_nicht()
    {
        Assert.Null(await new KanalAufloeser(_helix).AufloesenAsync("kein gültiger name", Ct));
        await _helix.DidNotReceive().NutzerNachLoginAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Gefolgte_Kanaele_kommen_von_Helix()
    {
        IReadOnlyList<Kanal> gefolgt = [new Kanal("1", "eins", "Eins")];
        _helix.GefolgteKanaeleAsync(Arg.Any<CancellationToken>()).Returns(gefolgt);

        Assert.Same(gefolgt, await new KanalAufloeser(_helix).GefolgteKanaeleAsync(Ct));
    }
}
