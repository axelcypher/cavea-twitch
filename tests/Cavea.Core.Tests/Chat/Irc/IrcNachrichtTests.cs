using Cavea.Core.Chat.Irc;
using Xunit;

namespace Cavea.Core.Tests.Chat.Irc;

public sealed class IrcNachrichtTests
{
    [Fact]
    public void Privmsg_mit_Tags_aus_der_Doku()
    {
        const string zeile = "@badge-info=;badges=broadcaster/1;client-nonce=28e05b1c83f1e916ca1710c44b014515;color=#0000FF;display-name=foofoo;emotes=62835:0-10;first-msg=0;flags=;id=f80a19d6-e35a-4273-82d0-cd87f614e767;mod=0;room-id=713936733;subscriber=0;tmi-sent-ts=1642696567751;turbo=0;user-id=713936733;user-type= :foofoo!foofoo@foofoo.tmi.twitch.tv PRIVMSG #bar :bleedPurple";

        var nachricht = IrcNachricht.Parsen(zeile)!;

        Assert.Equal("PRIVMSG", nachricht.Kommando);
        Assert.Equal("foofoo!foofoo@foofoo.tmi.twitch.tv", nachricht.Praefix);
        Assert.Equal("foofoo", nachricht.Absender);
        Assert.Equal("bar", nachricht.Kanal);
        Assert.Equal("bleedPurple", nachricht.Text);
        Assert.Equal("broadcaster/1", nachricht.Tag("badges"));
        Assert.Equal("62835:0-10", nachricht.Tag("emotes"));
        Assert.Equal("#0000FF", nachricht.Tag("color"));
        Assert.Equal("", nachricht.Tag("badge-info"));
        Assert.Null(nachricht.TagMitWert("badge-info"));
        Assert.Null(nachricht.Tag("gibt-es-nicht"));
        Assert.Equal("713936733", nachricht.Tag("room-id"));
    }

    [Fact]
    public void Usernotice_mit_Escaping_aus_der_Doku()
    {
        const string zeile = @"@badge-info=;badges=staff/1,broadcaster/1,turbo/1;color=#008000;display-name=ronni;emotes=;id=db25007f-7a18-43eb-9379-80131e44d633;login=ronni;mod=0;msg-id=resub;msg-param-cumulative-months=6;msg-param-streak-months=2;msg-param-should-share-streak=1;msg-param-sub-plan=Prime;msg-param-sub-plan-name=Prime;room-id=12345678;subscriber=1;system-msg=ronni\shas\ssubscribed\sfor\s6\smonths!;tmi-sent-ts=1507246572675;turbo=1;user-id=87654321;user-type=staff :tmi.twitch.tv USERNOTICE #dallas :Great stream -- keep it up!";

        var nachricht = IrcNachricht.Parsen(zeile)!;

        Assert.Equal("USERNOTICE", nachricht.Kommando);
        Assert.Equal("ronni has subscribed for 6 months!", nachricht.Tag("system-msg"));
        Assert.Equal("Great stream -- keep it up!", nachricht.Text);
        Assert.Equal("dallas", nachricht.Kanal);
        Assert.Equal("tmi.twitch.tv", nachricht.Praefix);
    }

    [Theory]
    [InlineData(@"a\sb", "a b")]
    [InlineData(@"a\:b", "a;b")]
    [InlineData(@"a\\b", @"a\b")]
    [InlineData(@"a\rb\nc", "a\rb\nc")]
    [InlineData(@"\\s", @"\s")]
    [InlineData(@"a\xb", "axb")]
    [InlineData(@"ende\", "ende")]
    [InlineData("ohne", "ohne")]
    [InlineData("", "")]
    public void Tag_Werte_werden_entschluesselt(string roh, string erwartet) =>
        Assert.Equal(erwartet, IrcNachricht.TagWertEntschluesseln(roh));

    [Theory]
    [InlineData("a b;c\\d\r\n")]
    [InlineData("885196de-cb67-427a-baa8-82f9b0fcd05f")]
    [InlineData("")]
    public void Verschluesseln_und_entschluesseln_sind_umkehrbar(string wert) =>
        Assert.Equal(wert, IrcNachricht.TagWertEntschluesseln(IrcNachricht.TagWertVerschluesseln(wert)));

    [Fact]
    public void Ping_ohne_Tags_und_Praefix()
    {
        var nachricht = IrcNachricht.Parsen("PING :tmi.twitch.tv\r\n")!;

        Assert.Equal("PING", nachricht.Kommando);
        Assert.Null(nachricht.Praefix);
        Assert.Empty(nachricht.Tags);
        Assert.Equal(["tmi.twitch.tv"], nachricht.Parameter);
    }

    [Fact]
    public void Numerische_Antwort_mit_mehreren_Parametern()
    {
        var nachricht = IrcNachricht.Parsen(":bar.tmi.twitch.tv 353 bar = #twitchdev :xhipgamer blushyface mauerbac_bot")!;

        Assert.Equal("353", nachricht.Kommando);
        Assert.Equal(["bar", "=", "#twitchdev", "xhipgamer blushyface mauerbac_bot"], nachricht.Parameter);
    }

    [Fact]
    public void Clearchat_ohne_Nutzer_und_mit_Nutzer()
    {
        var alle = IrcNachricht.Parsen("@room-id=12345678;tmi-sent-ts=1642715695392 :tmi.twitch.tv CLEARCHAT #dallas")!;
        var einer = IrcNachricht.Parsen("@ban-duration=350;room-id=12345678;target-user-id=87654321;tmi-sent-ts=1642719320727 :tmi.twitch.tv CLEARCHAT #dallas :ronni")!;

        Assert.Equal("dallas", alle.Kanal);
        Assert.Null(alle.Text);
        Assert.Equal("ronni", einer.Text);
        Assert.Equal("350", einer.Tag("ban-duration"));
    }

    [Fact]
    public void Anmeldefehler_ohne_Kanal()
    {
        var nachricht = IrcNachricht.Parsen(":tmi.twitch.tv NOTICE * :Login authentication failed")!;

        Assert.Equal("NOTICE", nachricht.Kommando);
        Assert.Null(nachricht.Kanal);
        Assert.Equal("Login authentication failed", nachricht.Text);
    }

    [Fact]
    public void Text_mit_Doppelpunkten_und_mehrfachen_Leerzeichen()
    {
        var nachricht = IrcNachricht.Parsen(":a!a@a.tmi.twitch.tv  PRIVMSG   #kanal  ::) Zeit: 12:00  ")!;

        Assert.Equal("PRIVMSG", nachricht.Kommando);
        Assert.Equal("kanal", nachricht.Kanal);
        Assert.Equal(":) Zeit: 12:00  ", nachricht.Text);
    }

    [Fact]
    public void Tag_ohne_Wert_und_doppelter_Schluessel()
    {
        var nachricht = IrcNachricht.Parsen("@vip;a=1;a=2;;=x :tmi.twitch.tv USERSTATE #k")!;

        Assert.Equal("", nachricht.Tag("vip"));
        Assert.Equal("2", nachricht.Tag("a"));
        Assert.Equal(2, nachricht.Tags.Count);
    }

    [Fact]
    public void Reply_Tags_werden_entschluesselt()
    {
        const string zeile = @"@reply-parent-display-name=Ronni;reply-parent-msg-body=Hallo\swie\sgeht's\:\s:);reply-parent-msg-id=abc;reply-parent-user-login=ronni :x!x@x.tmi.twitch.tv PRIVMSG #k :@Ronni gut";

        var nachricht = IrcNachricht.Parsen(zeile)!;

        Assert.Equal("Hallo wie geht's; :)", nachricht.Tag("reply-parent-msg-body"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("@nurtags")]
    [InlineData(":nurpraefix")]
    [InlineData("@a=b :praefix")]
    public void Ungueltige_Zeilen_ergeben_null(string zeile) => Assert.Null(IrcNachricht.Parsen(zeile));

    [Fact]
    public void Zeilen_werden_an_CrLf_getrennt()
    {
        var zeilen = IrcZeilen.Teilen(":tmi.twitch.tv 001 ich :Welcome, GLHF!\r\n:tmi.twitch.tv 002 ich :Your host is tmi.twitch.tv\r\nPING :tmi.twitch.tv").ToList();

        Assert.Equal(3, zeilen.Count);
        Assert.Equal("PING :tmi.twitch.tv", zeilen[2]);
        Assert.All(zeilen, z => Assert.DoesNotContain('\r', z));
    }
}
