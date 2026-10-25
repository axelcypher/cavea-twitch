using Cavea.App.Chat;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Chat;
using Cavea.Core.Emotes;
using NSubstitute;

namespace Cavea.App.Tests.Chat;

public sealed class ChatZeilenFabrikTests
{
    private readonly FakeBildCache _bilder = new();
    private readonly IChatZeilenKontext _kontext = Substitute.For<IChatZeilenKontext>();

    [Fact]
    public void Fragmente_werden_fuer_die_Anzeige_aufbereitet()
    {
        var fabrik = new ChatZeilenFabrik(_bilder);
        var emote = Chatdaten.Emote("catJAM");
        var ueberlagerung = Chatdaten.Emote("RainTime", EmoteQuelle.SiebenTv, nullbreite: true);
        var nachricht = Chatdaten.Nachricht("1", "n1", "x", fragmente:
        [
            new TextFragment("hi "),
            new EmoteFragment(emote, [ueberlagerung]),
            new ErwaehnungFragment("@Beta", "beta"),
            new LinkFragment("example.org", new Uri("https://example.org")),
        ]);

        var zeile = fabrik.Nachricht(nachricht, _kontext);

        Assert.IsType<TextAnzeige>(zeile.Fragmente[0]);
        var emoteAnzeige = Assert.IsType<EmoteAnzeige>(zeile.Fragmente[1]);
        Assert.Equal("catJAM\n7TV-Emote", emoteAnzeige.Beschreibung);
        Assert.Same(_bilder.Holen(emote.Bild2x), emoteAnzeige.Bild);
        Assert.Equal("RainTime", Assert.Single(emoteAnzeige.Ueberlagerungen).Name);
        Assert.Equal("beta", Assert.IsType<ErwaehnungAnzeige>(zeile.Fragmente[2]).Login);
        Assert.Equal(new Uri("https://example.org"), Assert.IsType<LinkAnzeige>(zeile.Fragmente[3]).Ziel);
    }

    [Fact]
    public void Badges_nutzen_das_2x_Bild_und_behalten_ihren_Titel()
    {
        var fabrik = new ChatZeilenFabrik(_bilder);
        var badge = new Badge("moderator", "1", "Moderator", new Uri("https://cdn.test/mod1"), new Uri("https://cdn.test/mod2"));

        var zeile = fabrik.Nachricht(Chatdaten.Nachricht("1", "n1", "x") with { Badges = [badge] }, _kontext);

        var anzeige = Assert.Single(zeile.Badges);
        Assert.Equal("Moderator", anzeige.Titel);
        Assert.Equal(new Uri("https://cdn.test/mod2"), anzeige.Bild.Adresse);
    }

    [Fact]
    public void Hinweis_mit_Begleitnachricht_wird_eine_Zeile()
    {
        var fabrik = new ChatZeilenFabrik(_bilder);

        var zeile = fabrik.Hinweis(new ChatHinweis("1", Chatdaten.Zeit, "resub", "Beta abonniert seit 12 Monaten", Chatdaten.Nachricht("1", "n1", "Danke!")), _kontext);

        Assert.Equal("resub", zeile.Art);
        Assert.Equal("n1", zeile.Begleitnachricht!.Id);
        Assert.Contains("Danke!", zeile.Barrierefreitext, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("beta", "Beta", "Beta")]
    [InlineData("user123", "ユーザー", "user123")]
    public void Erwaehnungsname_ist_der_Anzeigename_nur_bei_gleicher_Schreibung(string login, string anzeigename, string erwartet) =>
        Assert.Equal(erwartet, ChatZeilenFabrik.Erwaehnungsname(login, anzeigename));

    [Theory]
    [InlineData(EmoteQuelle.Twitch, "Twitch")]
    [InlineData(EmoteQuelle.SiebenTv, "7TV")]
    [InlineData(EmoteQuelle.Bttv, "BTTV")]
    [InlineData(EmoteQuelle.Ffz, "FFZ")]
    public void Quellen_haben_lesbare_Namen(EmoteQuelle quelle, string erwartet) =>
        Assert.Equal(erwartet, ChatZeilenFabrik.QuellenName(quelle));
}
