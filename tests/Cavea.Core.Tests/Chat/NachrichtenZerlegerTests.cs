using Cavea.Core.Chat;
using Cavea.Core.Emotes;
using Xunit;

namespace Cavea.Core.Tests.Chat;

public sealed class NachrichtenZerlegerTests
{
    private static readonly EmoteTabelle Drittanbieter = new(
    [
        Emote("7tv-kekw", "KEKW", EmoteQuelle.SiebenTv),
        Emote("7tv-hut", "PartyHat", EmoteQuelle.SiebenTv, nullbreite: true),
        Emote("7tv-schnee", "SnowTime", EmoteQuelle.SiebenTv, nullbreite: true),
        Emote("bttv-w", "w!", EmoteQuelle.Bttv) with { Modifikator = true },
        Emote("ffz-hyper", "ffzHyper", EmoteQuelle.Ffz) with { Modifikator = true },
        Emote("bttv-kekw", "KEKW", EmoteQuelle.Bttv),
    ]);

    private static readonly EmoteTabelle Twitch = new(
    [
        TwitchEmotes.Erstellen("25", "Kappa", animiert: false),
        TwitchEmotes.Erstellen("emotesv2_tanz", "TwitchTanz", animiert: true),
    ]);

    [Fact]
    public void TextOhneEmotesBleibtEinFragment()
    {
        var fragmente = Zerlegen("Hallo  Welt", null);

        Assert.Equal([new TextFragment("Hallo  Welt")], fragmente);
    }

    [Fact]
    public void TwitchEmotesAusDemTagBeispielDerDoku()
    {
        var fragmente = Zerlegen("Kappa Keepo Kappa", "25:0-4,12-16/1902:6-10");

        Assert.Equal(5, fragmente.Count);
        Assert.Equal("25", EmoteAn(fragmente, 0).Id);
        Assert.Equal(new TextFragment(" "), fragmente[1]);
        Assert.Equal("1902", EmoteAn(fragmente, 2).Id);
        Assert.Equal("Keepo", EmoteAn(fragmente, 2).Name);
        Assert.Equal("25", EmoteAn(fragmente, 4).Id);
        Assert.Equal(new Uri("https://static-cdn.jtvnw.net/emoticons/v2/1902/default/dark/1.0"), EmoteAn(fragmente, 2).Bild1x);
        Assert.Equal(new Uri("https://static-cdn.jtvnw.net/emoticons/v2/1902/default/dark/3.0"), EmoteAn(fragmente, 2).Bild4x);
    }

    [Fact]
    public void EmotePositionenZaehlenCodepointsNichtUtf16()
    {
        // „😀“ ist ein Codepoint, aber zwei UTF-16-Zeichen; Kappa beginnt bei Codepoint 2.
        var fragmente = Zerlegen("😀 Kappa 😀 Kappa", "25:2-6,10-14");

        Assert.Equal(new TextFragment("😀 "), fragmente[0]);
        Assert.Equal("Kappa", EmoteAn(fragmente, 1).Name);
        Assert.Equal(new TextFragment(" 😀 "), fragmente[2]);
        Assert.Equal("Kappa", EmoteAn(fragmente, 3).Name);
        Assert.Equal(4, fragmente.Count);
    }

    [Fact]
    public void ZusammengesetzteEmojisZaehlenJedenCodepoint()
    {
        // Familie aus vier Personen mit Nullbreiten-Verbindern: 7 Codepoints, 11 UTF-16-Zeichen.
        const string familie = "👨‍👩‍👧‍👦";
        var fragmente = Zerlegen($"{familie} Kappa", "25:8-12");

        Assert.Equal(new TextFragment(familie + " "), fragmente[0]);
        Assert.Equal("Kappa", EmoteAn(fragmente, 1).Name);
    }

    [Fact]
    public void BekannteTwitchEmotesBehaltenAnimiert()
    {
        var fragmente = Zerlegen("TwitchTanz", "emotesv2_tanz:0-9");

        Assert.True(EmoteAn(fragmente, 0).Animiert);
    }

    [Theory]
    [InlineData("25:0-99")]
    [InlineData("25:5-2")]
    [InlineData("25:x-4")]
    [InlineData("25:-1-4")]
    [InlineData("kaputt")]
    [InlineData(":0-4")]
    public void UngueltigeBereicheWerdenIgnoriert(string tag) =>
        Assert.Equal(new Fragment[] { new TextFragment("Kappa") }, Zerlegen("Kappa", tag));

    [Fact]
    public void UeberlappendeBereicheZaehlenEinmal()
    {
        var fragmente = Zerlegen("Kappa", "25:0-4,0-4/26:2-3");

        Assert.Equal("25", Assert.IsType<EmoteFragment>(Assert.Single(fragmente)).Emote.Id);
    }

    [Fact]
    public void DrittanbieterEmotesNurAlsGanzesWortUndMitGrossKleinschreibung()
    {
        var fragmente = Zerlegen("KEKW kekw KEKWW xKEKW KEKW,", null);

        Assert.Equal("7tv-kekw", EmoteAn(fragmente, 0).Id);
        Assert.Equal(new TextFragment(" kekw KEKWW xKEKW KEKW,"), fragmente[1]);
        Assert.Equal(2, fragmente.Count);
    }

    [Fact]
    public void BeiGleichemNamenGewinntDerVorrang()
    {
        var fragmente = Zerlegen("KEKW", null);

        Assert.Equal(EmoteQuelle.SiebenTv, EmoteAn(fragmente, 0).Quelle);
    }

    [Fact]
    public void NullbreiteLegtSichUeberDasVorigeEmoteOhneLeerraum()
    {
        var fragmente = Zerlegen("Hallo KEKW PartyHat SnowTime du", null);

        Assert.Equal(3, fragmente.Count);
        Assert.Equal(new TextFragment("Hallo "), fragmente[0]);
        var emote = Assert.IsType<EmoteFragment>(fragmente[1]);
        Assert.Equal("KEKW", emote.Emote.Name);
        Assert.Equal(["PartyHat", "SnowTime"], emote.Ueberlagerungen.Select(u => u.Name));
        Assert.Equal(new TextFragment(" du"), fragmente[2]);
    }

    [Fact]
    public void NullbreiteUeberTwitchEmoteAusDemTag()
    {
        var fragmente = Zerlegen("Kappa PartyHat", "25:0-4");

        var emote = Assert.IsType<EmoteFragment>(Assert.Single(fragmente));
        Assert.Equal("25", emote.Emote.Id);
        Assert.Equal("PartyHat", Assert.Single(emote.Ueberlagerungen).Name);
    }

    [Fact]
    public void NullbreiteOhneVorigesEmoteStehtAllein()
    {
        var fragmente = Zerlegen("PartyHat hallo PartyHat", null);

        Assert.Empty(EmoteFragmentAn(fragmente, 0).Ueberlagerungen);
        Assert.Equal(new TextFragment(" hallo "), fragmente[1]);
        Assert.Empty(EmoteFragmentAn(fragmente, 2).Ueberlagerungen);
    }

    [Theory]
    [InlineData("w! KEKW")]
    [InlineData("KEKW ffzHyper")]
    public void EffektModifierWerdenAusgeblendet(string text)
    {
        var emote = Assert.IsType<EmoteFragment>(Assert.Single(Zerlegen(text, null)));

        Assert.Equal("KEKW", emote.Emote.Name);
    }

    [Fact]
    public void ModifierMittenImTextHinterlaesstEinLeerzeichen()
    {
        var fragmente = Zerlegen("schau w! KEKW", null);

        Assert.Equal(2, fragmente.Count);
        Assert.Equal(new TextFragment("schau "), fragmente[0]);
        Assert.Equal("KEKW", EmoteAn(fragmente, 1).Name);
    }

    [Theory]
    [InlineData("@Tobi hallo", "@Tobi", "tobi", " hallo")]
    [InlineData("@tobi_99, na?", "@tobi_99", "tobi_99", ", na?")]
    [InlineData("@x!", "@x", "x", "!")]
    public void ErwaehnungenMitNachfolgendemText(string text, string erwaehnung, string login, string rest)
    {
        var fragmente = Zerlegen(text, null);

        Assert.Equal(new ErwaehnungFragment(erwaehnung, login), fragmente[0]);
        Assert.Equal(new TextFragment(rest), fragmente[1]);
    }

    [Theory]
    [InlineData("@ allein")]
    [InlineData("mail@beispiel.de")]
    [InlineData("@abcdefghijklmnopqrstuvwxyz")]
    public void KeineErwaehnung(string text) => Assert.Equal([new TextFragment(text)], Zerlegen(text, null));

    [Theory]
    [InlineData("https://twitch.tv/papaplatte", "https://twitch.tv/papaplatte", "https://twitch.tv/papaplatte")]
    [InlineData("http://beispiel.de/a?b=c", "http://beispiel.de/a?b=c", "http://beispiel.de/a?b=c")]
    [InlineData("www.beispiel.de", "www.beispiel.de", "https://www.beispiel.de/")]
    [InlineData("HTTPS://BEISPIEL.DE", "HTTPS://BEISPIEL.DE", "https://beispiel.de/")]
    public void LinksWerdenErkannt(string text, string linkText, string ziel)
    {
        var link = Assert.IsType<LinkFragment>(Assert.Single(Zerlegen(text, null)));

        Assert.Equal(linkText, link.Text);
        Assert.Equal(new Uri(ziel), link.Ziel);
    }

    [Fact]
    public void SatzzeichenUndKlammernUmLinksBleibenText()
    {
        var fragmente = Zerlegen("(siehe https://beispiel.de/seite).", null);

        Assert.Equal(
            new Fragment[]
            {
                new TextFragment("(siehe "),
                new LinkFragment("https://beispiel.de/seite", new Uri("https://beispiel.de/seite")),
                new TextFragment(")."),
            },
            fragmente);
    }

    [Fact]
    public void KlammernInnerhalbEinesLinksBleibenErhalten()
    {
        var fragmente = Zerlegen("https://de.wikipedia.org/wiki/Kiel_(Schiff)", null);

        Assert.Equal("https://de.wikipedia.org/wiki/Kiel_(Schiff)", Assert.IsType<LinkFragment>(Assert.Single(fragmente)).Text);
    }

    [Theory]
    [InlineData("http://localhost")]
    [InlineData("ftp://beispiel.de")]
    [InlineData("www.")]
    [InlineData("beispiel.de")]
    public void KeinLink(string text) => Assert.Equal([new TextFragment(text)], Zerlegen(text, null));

    [Fact]
    public void UeberspringenEntferntDenAntwortPraefixUndVerschiebtPositionen()
    {
        // Twitch stellt „@Ronni “ voran; die Emote-Position zählt ab dem vollen Text.
        var fragmente = Zerlegen("@Ronni Kappa gut", "25:7-11", ueberspringen: 7);

        Assert.Equal("Kappa", EmoteAn(fragmente, 0).Name);
        Assert.Equal(new TextFragment(" gut"), fragmente[1]);
        Assert.Equal(2, fragmente.Count);
    }

    [Fact]
    public void EmoteImUebersprungenenBereichWirdIgnoriert()
    {
        var fragmente = Zerlegen("@Kappa hallo", "25:1-5", ueberspringen: 7);

        Assert.Equal([new TextFragment("hallo")], fragmente);
    }

    [Fact]
    public void EigeneNachrichtenErkennenTwitchEmotesNachName()
    {
        var fragmente = NachrichtenZerleger.Zerlegen("Kappa KEKW", null, 0, Twitch, Drittanbieter, twitchNachName: true);

        Assert.Equal(EmoteQuelle.Twitch, EmoteAn(fragmente, 0).Quelle);
        Assert.Equal(EmoteQuelle.SiebenTv, EmoteAn(fragmente, 2).Quelle);
    }

    [Fact]
    public void FremdeNachrichtenErkennenTwitchEmotesNichtNachName()
    {
        var fragmente = Zerlegen("Kappa", null);

        Assert.Equal([new TextFragment("Kappa")], fragmente);
    }

    [Fact]
    public void CodepointsZaehltSurrogatpaareEinfach()
    {
        Assert.Equal(3, NachrichtenZerleger.Codepoints("a😀b"));
        Assert.Equal(1, NachrichtenZerleger.Codepoints("\uD800"));
        Assert.Equal(0, NachrichtenZerleger.Codepoints(""));
    }

    private static IReadOnlyList<Fragment> Zerlegen(string text, string? emotesTag, int ueberspringen = 0) =>
        NachrichtenZerleger.Zerlegen(text, emotesTag, ueberspringen, Twitch, Drittanbieter, twitchNachName: false);

    private static Emote EmoteAn(IReadOnlyList<Fragment> fragmente, int index) => EmoteFragmentAn(fragmente, index).Emote;

    private static EmoteFragment EmoteFragmentAn(IReadOnlyList<Fragment> fragmente, int index) => Assert.IsType<EmoteFragment>(fragmente[index]);

    private static Emote Emote(string id, string name, EmoteQuelle quelle, bool nullbreite = false) =>
        new(id, name, quelle, new Uri($"https://cdn.test/{id}/1"), new Uri($"https://cdn.test/{id}/2"), new Uri($"https://cdn.test/{id}/4"), false, nullbreite);
}
