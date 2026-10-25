using Cavea.Core.Chat;
using Cavea.Core.Chat.Irc;
using Cavea.Core.Emotes;
using Xunit;

namespace Cavea.Core.Tests.Chat;

public sealed class ChatAbbildungTests
{
    private static readonly DateTimeOffset Jetzt = new(2026, 10, 25, 12, 0, 0, TimeSpan.Zero);
    private static readonly EigenerNutzer Ich = new("999", "ich", "Ich");

    private static readonly BadgeTabelle KanalBadges = new([Satz("subscriber", "12", "Abo 1 Jahr (Kanal)")]);
    private static readonly BadgeTabelle GlobaleBadges = new([Satz("subscriber", "12", "Abo global"), Satz("premium", "1", "Prime Gaming")]);

    private static readonly EmoteTabelle Drittanbieter = new(
    [
        new Emote("7tv-1", "KEKW", EmoteQuelle.SiebenTv, new Uri("https://cdn.7tv.app/emote/7tv-1/1x.png"), new Uri("https://cdn.7tv.app/emote/7tv-1/2x.png"), new Uri("https://cdn.7tv.app/emote/7tv-1/4x.png"), false, false),
    ]);

    [Fact]
    public void Privmsg_wird_zur_Chat_Nachricht()
    {
        var nachricht = Nachricht("@badge-info=subscriber/14;badges=subscriber/12,premium/1,unbekannt/1;color=#0D4200;display-name=Ronni;emotes=25:0-4;id=b34ccfc7-4977-403a-8a94-33c6bac34fb8;room-id=1337;tmi-sent-ts=1507246572675;user-id=4711 :ronni!ronni@ronni.tmi.twitch.tv PRIVMSG #kanal :Kappa KEKW hallo ich");

        Assert.Equal("b34ccfc7-4977-403a-8a94-33c6bac34fb8", nachricht.Id);
        Assert.Equal("1337", nachricht.KanalId);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1507246572675), nachricht.Zeit);
        Assert.Equal(new ChatNutzer("4711", "ronni", "Ronni", "#0D4200"), nachricht.Absender);
        Assert.Equal(["subscriber", "premium"], nachricht.Badges.Select(b => b.SatzId));
        Assert.Equal("Abo 1 Jahr (Kanal)", nachricht.Badges[0].Titel);
        Assert.Equal("Kappa KEKW hallo ich", nachricht.Rohtext);
        Assert.Equal("25", Assert.IsType<EmoteFragment>(nachricht.Fragmente[0]).Emote.Id);
        Assert.Equal("KEKW", Assert.IsType<EmoteFragment>(nachricht.Fragmente[2]).Emote.Name);
        Assert.True(nachricht.IstHervorgehoben);
        Assert.False(nachricht.IstEigene);
        Assert.False(nachricht.IstAktion);
        Assert.False(nachricht.IstPunkteHervorhebung);
        Assert.Equal(0, nachricht.Bits);
        Assert.Null(nachricht.Antwort);
    }

    [Fact]
    public void Ohne_Farbe_und_Anzeigename_gilt_der_Login()
    {
        var nachricht = Nachricht("@color=;display-name=;id=1;room-id=1;user-id=2 :ronni!ronni@ronni.tmi.twitch.tv PRIVMSG #kanal :hi");

        Assert.Null(nachricht.Absender.Farbe);
        Assert.Equal("ronni", nachricht.Absender.Anzeigename);
        Assert.False(nachricht.IstHervorgehoben);
    }

    [Fact]
    public void Ohne_RoomId_und_Zeitstempel_gelten_Kanal_und_jetzt()
    {
        var nachricht = Nachricht(":ronni!ronni@ronni.tmi.twitch.tv PRIVMSG #kanal :hi");

        Assert.Equal("kanal-id", nachricht.KanalId);
        Assert.Equal(Jetzt, nachricht.Zeit);
    }

    [Fact]
    public void Me_Nachricht_mit_Emote_Position_hinter_Action()
    {
        var nachricht = Nachricht("@emotes=25:6-10;id=1;room-id=1;user-id=2 :ronni!ronni@ronni.tmi.twitch.tv PRIVMSG #kanal :\u0001ACTION winkt Kappa\u0001");

        Assert.True(nachricht.IstAktion);
        Assert.Equal("winkt Kappa", nachricht.Rohtext);
        Assert.Equal("Kappa", Assert.IsType<EmoteFragment>(nachricht.Fragmente[1]).Emote.Name);
    }

    [Fact]
    public void Antwort_entfernt_den_Namen_Praefix_und_behaelt_Emote_Positionen()
    {
        var nachricht = Nachricht(@"@emotes=25:7-11;id=2;reply-parent-display-name=Ronni;reply-parent-msg-body=wie\sgeht's?;reply-parent-msg-id=abc;reply-parent-user-id=4711;reply-parent-user-login=ronni;room-id=1;user-id=3 :anna!anna@anna.tmi.twitch.tv PRIVMSG #kanal :@Ronni Kappa gut");

        Assert.Equal(new Antwortbezug("abc", "ronni", "Ronni", "wie geht's?"), nachricht.Antwort);
        Assert.Equal("Kappa gut", nachricht.Rohtext);
        Assert.Equal("Kappa", Assert.IsType<EmoteFragment>(nachricht.Fragmente[0]).Emote.Name);
        Assert.Equal(new TextFragment(" gut"), nachricht.Fragmente[1]);
    }

    [Fact]
    public void Antwort_auf_mich_ist_hervorgehoben()
    {
        var nachricht = Nachricht("@id=2;reply-parent-display-name=Ich;reply-parent-msg-body=frage;reply-parent-msg-id=abc;reply-parent-user-login=ich;room-id=1;user-id=3 :anna!anna@anna.tmi.twitch.tv PRIVMSG #kanal :@Ich klar");

        Assert.Equal("klar", nachricht.Rohtext);
        Assert.True(nachricht.IstHervorgehoben);
    }

    [Fact]
    public void Antwort_ohne_passenden_Praefix_bleibt_unveraendert()
    {
        var nachricht = Nachricht("@id=2;reply-parent-display-name=Ronni;reply-parent-msg-body=x;reply-parent-msg-id=abc;reply-parent-user-login=ronni;room-id=1;user-id=3 :anna!anna@anna.tmi.twitch.tv PRIVMSG #kanal :ganz normal");

        Assert.Equal("ganz normal", nachricht.Rohtext);
        Assert.NotNull(nachricht.Antwort);
    }

    [Fact]
    public void Bits_und_Punkte_Hervorhebung()
    {
        var bits = Nachricht("@bits=100;id=1;room-id=1;user-id=2 :ronni!ronni@ronni.tmi.twitch.tv PRIVMSG #kanal :cheer100");
        var hervorhebung = Nachricht("@msg-id=highlighted-message;id=1;room-id=1;user-id=2 :ronni!ronni@ronni.tmi.twitch.tv PRIVMSG #kanal :schau her");

        Assert.Equal(100, bits.Bits);
        Assert.True(hervorhebung.IstPunkteHervorhebung);
    }

    [Fact]
    public void Nachricht_vom_eigenen_Konto_ist_eigene_und_nie_hervorgehoben()
    {
        var nachricht = Nachricht("@id=1;room-id=1;user-id=999 :ich!ich@ich.tmi.twitch.tv PRIVMSG #kanal :ich bin ich");

        Assert.True(nachricht.IstEigene);
        Assert.False(nachricht.IstHervorgehoben);
    }

    [Fact]
    public void Usernotice_mit_Systemtext_und_Begleitnachricht()
    {
        var irc = IrcNachricht.Parsen(@"@badge-info=;badges=premium/1;color=#008000;display-name=ronni;emotes=;id=db25007f;login=ronni;msg-id=resub;room-id=12345678;system-msg=ronni\shas\ssubscribed\sfor\s6\smonths!;tmi-sent-ts=1507246572675;user-id=87654321 :tmi.twitch.tv USERNOTICE #dallas :Great stream -- keep it up!")!;

        var hinweis = ChatAbbildung.Hinweis(irc, Kontext(), Jetzt);

        Assert.Equal("resub", hinweis.Art);
        Assert.Equal("ronni has subscribed for 6 months!", hinweis.Systemtext);
        Assert.Equal("12345678", hinweis.KanalId);
        Assert.NotNull(hinweis.Begleitnachricht);
        Assert.Equal("ronni", hinweis.Begleitnachricht.Absender.Login);
        Assert.Equal("Great stream -- keep it up!", hinweis.Begleitnachricht.Rohtext);
        Assert.Equal("premium", Assert.Single(hinweis.Begleitnachricht.Badges).SatzId);
    }

    [Fact]
    public void Usernotice_ohne_Begleitnachricht_mit_Zeilenumbruch_im_Systemtext()
    {
        var irc = IrcNachricht.Parsen(@"@display-name=TestChannel;id=3d830f12;login=testchannel;msg-id=raid;room-id=33332222;system-msg=15\sraiders\sfrom\sTestChannel\shave\sjoined\n!;tmi-sent-ts=1507246572675;user-id=123456 :tmi.twitch.tv USERNOTICE #othertestchannel")!;

        var hinweis = ChatAbbildung.Hinweis(irc, Kontext(), Jetzt);

        Assert.Equal("raid", hinweis.Art);
        Assert.Equal("15 raiders from TestChannel have joined !", hinweis.Systemtext);
        Assert.Null(hinweis.Begleitnachricht);
    }

    [Fact]
    public void Clearmsg_mit_leerer_RoomId_nutzt_den_Kanal()
    {
        var irc = IrcNachricht.Parsen("@login=foo;room-id=;target-msg-id=94e6c7ff-bf98-4faa-af5d-7ad633a158a9;tmi-sent-ts=1642720582342 :tmi.twitch.tv CLEARMSG #bar :what a great day")!;

        var geloescht = ChatAbbildung.Geloescht(irc, Kontext(), Jetzt);

        Assert.Equal(new NachrichtGeloescht("kanal-id", DateTimeOffset.FromUnixTimeMilliseconds(1642720582342), "94e6c7ff-bf98-4faa-af5d-7ad633a158a9"), geloescht);
    }

    [Fact]
    public void Clearmsg_ohne_Ziel_ist_nichts() =>
        Assert.Null(ChatAbbildung.Geloescht(IrcNachricht.Parsen(":tmi.twitch.tv CLEARMSG #bar :x")!, Kontext(), Jetzt));

    [Theory]
    [InlineData("@ban-duration=350;room-id=12345678;target-user-id=87654321;tmi-sent-ts=1642719320727 :tmi.twitch.tv CLEARCHAT #dallas :ronni", "87654321", "ronni", 350)]
    [InlineData("@room-id=12345678;target-user-id=87654321;tmi-sent-ts=1642715756806 :tmi.twitch.tv CLEARCHAT #dallas :ronni", "87654321", "ronni", null)]
    [InlineData("@room-id=12345678;tmi-sent-ts=1642715695392 :tmi.twitch.tv CLEARCHAT #dallas", null, null, null)]
    public void Clearchat_fuer_Timeout_Bann_und_alles(string zeile, string? nutzerId, string? login, int? sekunden)
    {
        var geleert = ChatAbbildung.Geleert(IrcNachricht.Parsen(zeile)!, Kontext(), Jetzt);

        Assert.Equal("12345678", geleert.KanalId);
        Assert.Equal(nutzerId, geleert.NutzerId);
        Assert.Equal(login, geleert.NutzerLogin);
        Assert.Equal(sekunden is null ? null : TimeSpan.FromSeconds(sekunden.Value), geleert.Dauer);
    }

    [Fact]
    public void Roomstate_beim_Beitritt_und_teilweise_Aenderung()
    {
        var beitritt = ChatAbbildung.Raum(
            IrcNachricht.Parsen("@emote-only=0;followers-only=10;r9k=0;room-id=12345678;slow=0;subs-only=1 :tmi.twitch.tv ROOMSTATE #bar")!,
            Kontext(), null, Jetzt);
        var aenderung = ChatAbbildung.Raum(
            IrcNachricht.Parsen("@room-id=12345678;slow=10 :tmi.twitch.tv ROOMSTATE #bar")!,
            Kontext(), beitritt, Jetzt.AddMinutes(1));

        Assert.Equal(new RaumStatus("12345678", Jetzt, false, true, TimeSpan.FromMinutes(10), null, false), beitritt);
        Assert.Equal(new RaumStatus("12345678", Jetzt.AddMinutes(1), false, true, TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(10), false), aenderung);
    }

    [Fact]
    public void Follower_Modus_aus_und_ohne_Mindestdauer()
    {
        var aus = ChatAbbildung.Raum(IrcNachricht.Parsen("@followers-only=-1;room-id=1 :tmi.twitch.tv ROOMSTATE #bar")!, Kontext(), null, Jetzt);
        var sofort = ChatAbbildung.Raum(IrcNachricht.Parsen("@followers-only=0;r9k=1;emote-only=1;room-id=1 :tmi.twitch.tv ROOMSTATE #bar")!, Kontext(), aus, Jetzt);

        Assert.Null(aus.NurFollowerAb);
        Assert.Equal(TimeSpan.Zero, sofort.NurFollowerAb);
        Assert.True(sofort.Einzigartig);
        Assert.True(sofort.NurEmotes);
    }

    [Fact]
    public void Notice_wird_zur_Systemmeldung()
    {
        var meldung = ChatAbbildung.Meldung(
            IrcNachricht.Parsen("@msg-id=msg_slowmode :tmi.twitch.tv NOTICE #bar :This room is in slow mode and you are sending messages too quickly.")!,
            Kontext(), Jetzt);

        Assert.Equal(new Systemmeldung("kanal-id", Jetzt, "This room is in slow mode and you are sending messages too quickly."), meldung);
    }

    [Fact]
    public void Eigene_Nachricht_aus_Userstate()
    {
        var userState = IrcNachricht.Parsen("@badge-info=;badges=premium/1;color=#FF4500;display-name=Ich;emote-sets=0;id=eigene-id;mod=0;subscriber=0;user-type= :tmi.twitch.tv USERSTATE #kanal")!;
        var twitch = new EmoteTabelle([TwitchEmotes.Erstellen("25", "Kappa", animiert: false)]);
        var antwort = new Antwortbezug("abc", "ronni", "Ronni", "frage");

        var eigene = ChatAbbildung.EigeneNachricht(userState, "/me Kappa KEKW", antwort, Kontext(twitch), Jetzt);

        Assert.Equal("eigene-id", eigene.Id);
        Assert.Equal("kanal-id", eigene.KanalId);
        Assert.Equal(new ChatNutzer("999", "ich", "Ich", "#FF4500"), eigene.Absender);
        Assert.Equal("premium", Assert.Single(eigene.Badges).SatzId);
        Assert.True(eigene.IstEigene);
        Assert.True(eigene.IstAktion);
        Assert.False(eigene.IstHervorgehoben);
        Assert.Equal("Kappa KEKW", eigene.Rohtext);
        Assert.Equal(EmoteQuelle.Twitch, Assert.IsType<EmoteFragment>(eigene.Fragmente[0]).Emote.Quelle);
        Assert.Equal(EmoteQuelle.SiebenTv, Assert.IsType<EmoteFragment>(eigene.Fragmente[2]).Emote.Quelle);
        Assert.Same(antwort, eigene.Antwort);
    }

    [Fact]
    public void Badges_zuerst_aus_dem_Kanal_dann_global()
    {
        var badges = BadgeTabelle.Aufloesen("subscriber/12,premium/1,subscriber/99,kaputt,/1,x/", KanalBadges, GlobaleBadges);

        Assert.Equal(2, badges.Count);
        Assert.Equal("Abo 1 Jahr (Kanal)", badges[0].Titel);
        Assert.Equal("Prime Gaming", badges[1].Titel);
        Assert.Equal(new Uri("https://static-cdn.jtvnw.net/badges/v1/premium-1/1"), badges[1].Bild1x);
        Assert.Equal(new Uri("https://static-cdn.jtvnw.net/badges/v1/premium-1/2"), badges[1].Bild2x);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Ohne_Badges_keine_Badges(string? tag) => Assert.Empty(BadgeTabelle.Aufloesen(tag, KanalBadges, GlobaleBadges));

    private static ChatNachricht Nachricht(string zeile) => ChatAbbildung.Nachricht(IrcNachricht.Parsen(zeile)!, Kontext(), Jetzt);

    private static ChatKontext Kontext(EmoteTabelle? twitch = null) =>
        new("kanal-id", KanalBadges, GlobaleBadges, twitch ?? EmoteTabelle.Leer, Drittanbieter, Ich, Hervorhebung.Erstellen(["ich", "Ich"]));

    private static BadgeSatz Satz(string satz, string version, string titel) =>
        new(satz, [new BadgeVersion(
            version,
            titel,
            new Uri($"https://static-cdn.jtvnw.net/badges/v1/{satz}-{version}/1"),
            new Uri($"https://static-cdn.jtvnw.net/badges/v1/{satz}-{version}/2"),
            new Uri($"https://static-cdn.jtvnw.net/badges/v1/{satz}-{version}/3"))]);
}
