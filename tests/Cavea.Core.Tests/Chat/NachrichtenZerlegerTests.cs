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
    public void Text_ohne_Emotes_bleibt_ein_Fragment()
    {
        var fragmente = Zerlegen("Hallo  Welt", null);

        Assert.Equal([new TextFragment("Hallo  Welt")], fragmente);
    }

    [Fact]
    public void Twitch_Emotes_aus_dem_Tag_Beispiel_der_Doku()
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
    public void Emote_Positionen_zaehlen_Codepoints_nicht_Utf16()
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
    public void Zusammengesetzte_Emojis_zaehlen_jeden_Codepoint()
    {
        // Familie aus vier Personen mit Nullbreiten-Verbindern: 7 Codepoints, 11 UTF-16-Zeichen.
        const string familie = "👨‍👩‍👧‍👦";
        var fragmente = Zerlegen($"{familie} Kappa", "25:8-12");

        Assert.Equal(new TextFragment(familie + " "), fragmente[0]);
        Assert.Equal("Kappa", EmoteAn(fragmente, 1).Name);
    }

    [Fact]
    public void Bekannte_Twitch_Emotes_behalten_animiert()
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
    public void Ungueltige_Bereiche_werden_ignoriert(string tag) =>
        Assert.Equal(new Fragment[] { new TextFragment("Kappa") }, Zerlegen("Kappa", tag));

    [Fact]
    public void Ueberlappende_Bereiche_zaehlen_einmal()
    {
        var fragmente = Zerlegen("Kappa", "25:0-4,0-4/26:2-3");

        Assert.Equal("25", Assert.IsType<EmoteFragment>(Assert.Single(fragmente)).Emote.Id);
    }

    [Fact]
    public void Drittanbieter_Emotes_nur_als_ganzes_Wort_und_in_exakter_Schreibung()
    {
        var fragmente = Zerlegen("KEKW kekw KEKWW xKEKW KEKW,", null);

        Assert.Equal("7tv-kekw", EmoteAn(fragmente, 0).Id);
        Assert.Equal(new TextFragment(" kekw KEKWW xKEKW KEKW,"), fragmente[1]);
        Assert.Equal(2, fragmente.Count);
    }

    [Fact]
    public void Bei_gleichem_Namen_gewinnt_der_Vorrang()
    {
        var fragmente = Zerlegen("KEKW", null);

        Assert.Equal(EmoteQuelle.SiebenTv, EmoteAn(fragmente, 0).Quelle);
    }

    [Fact]
    public void Nullbreite_legt_sich_ueber_das_vorige_Emote_ohne_Leerraum()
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
    public void Nullbreite_ueber_Twitch_Emote_aus_dem_Tag()
    {
        var fragmente = Zerlegen("Kappa PartyHat", "25:0-4");

        var emote = Assert.IsType<EmoteFragment>(Assert.Single(fragmente));
        Assert.Equal("25", emote.Emote.Id);
        Assert.Equal("PartyHat", Assert.Single(emote.Ueberlagerungen).Name);
    }

    [Fact]
    public void Nullbreite_ohne_voriges_Emote_steht_allein()
    {
        var fragmente = Zerlegen("PartyHat hallo PartyHat", null);

        Assert.Empty(EmoteFragmentAn(fragmente, 0).Ueberlagerungen);
        Assert.Equal(new TextFragment(" hallo "), fragmente[1]);
        Assert.Empty(EmoteFragmentAn(fragmente, 2).Ueberlagerungen);
    }

    [Theory]
    [InlineData("w! KEKW")]
    [InlineData("KEKW ffzHyper")]
    public void Effekt_Modifier_werden_ausgeblendet(string text)
    {
        var emote = Assert.IsType<EmoteFragment>(Assert.Single(Zerlegen(text, null)));

        Assert.Equal("KEKW", emote.Emote.Name);
    }

    [Fact]
    public void Modifier_mitten_im_Text_hinterlaesst_ein_Leerzeichen()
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
    public void Erwaehnungen_mit_nachfolgendem_Text(string text, string erwaehnung, string login, string rest)
    {
        var fragmente = Zerlegen(text, null);

        Assert.Equal(new ErwaehnungFragment(erwaehnung, login), fragmente[0]);
        Assert.Equal(new TextFragment(rest), fragmente[1]);
    }

    [Theory]
    [InlineData("@ allein")]
    [InlineData("mail@beispiel.de")]
    [InlineData("@abcdefghijklmnopqrstuvwxyz")]
    public void Keine_Erwaehnung(string text) => Assert.Equal([new TextFragment(text)], Zerlegen(text, null));

    [Theory]
    [InlineData("https://twitch.tv/papaplatte", "https://twitch.tv/papaplatte", "https://twitch.tv/papaplatte")]
    [InlineData("http://beispiel.de/a?b=c", "http://beispiel.de/a?b=c", "http://beispiel.de/a?b=c")]
    [InlineData("www.beispiel.de", "www.beispiel.de", "https://www.beispiel.de/")]
    [InlineData("HTTPS://BEISPIEL.DE", "HTTPS://BEISPIEL.DE", "https://beispiel.de/")]
    public void Links_werden_erkannt(string text, string linkText, string ziel)
    {
        var link = Assert.IsType<LinkFragment>(Assert.Single(Zerlegen(text, null)));

        Assert.Equal(linkText, link.Text);
        Assert.Equal(new Uri(ziel), link.Ziel);
    }

    [Fact]
    public void Satzzeichen_und_Klammern_um_Links_bleiben_Text()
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
    public void Klammern_innerhalb_eines_Links_bleiben_erhalten()
    {
        var fragmente = Zerlegen("https://de.wikipedia.org/wiki/Kiel_(Schiff)", null);

        Assert.Equal("https://de.wikipedia.org/wiki/Kiel_(Schiff)", Assert.IsType<LinkFragment>(Assert.Single(fragmente)).Text);
    }

    [Theory]
    [InlineData("http://localhost")]
    [InlineData("ftp://beispiel.de")]
    [InlineData("www.")]
    [InlineData("beispiel.de")]
    public void Kein_Link(string text) => Assert.Equal([new TextFragment(text)], Zerlegen(text, null));

    [Fact]
    public void Ueberspringen_entfernt_den_Antwort_Praefix_und_verschiebt_Positionen()
    {
        // Twitch stellt „@Ronni “ voran; die Emote-Position zählt ab dem vollen Text.
        var fragmente = Zerlegen("@Ronni Kappa gut", "25:7-11", ueberspringen: 7);

        Assert.Equal("Kappa", EmoteAn(fragmente, 0).Name);
        Assert.Equal(new TextFragment(" gut"), fragmente[1]);
        Assert.Equal(2, fragmente.Count);
    }

    [Fact]
    public void Emote_im_uebersprungenen_Bereich_wird_ignoriert()
    {
        var fragmente = Zerlegen("@Kappa hallo", "25:1-5", ueberspringen: 7);

        Assert.Equal([new TextFragment("hallo")], fragmente);
    }

    [Fact]
    public void Eigene_Nachrichten_erkennen_Twitch_Emotes_nach_Name()
    {
        var fragmente = NachrichtenZerleger.Zerlegen("Kappa KEKW", null, 0, Twitch, Drittanbieter, twitchNachName: true);

        Assert.Equal(EmoteQuelle.Twitch, EmoteAn(fragmente, 0).Quelle);
        Assert.Equal(EmoteQuelle.SiebenTv, EmoteAn(fragmente, 2).Quelle);
    }

    [Fact]
    public void Fremde_Nachrichten_erkennen_Twitch_Emotes_nicht_nach_Name()
    {
        var fragmente = Zerlegen("Kappa", null);

        Assert.Equal([new TextFragment("Kappa")], fragmente);
    }

    [Fact]
    public void Einzelnes_Surrogat_zaehlt_als_ein_Codepoint()
    {
        // Ein kaputtes Surrogat vor dem Emote verschiebt die Position nur um einen Codepoint, wie bei Twitch.
        var fragmente = Zerlegen("\uD800 Kappa", "25:2-6");

        Assert.Equal("Kappa", Assert.IsType<EmoteFragment>(fragmente[1]).Emote.Name);
    }

    private static IReadOnlyList<Fragment> Zerlegen(string text, string? emotesTag, int ueberspringen = 0) =>
        NachrichtenZerleger.Zerlegen(text, emotesTag, ueberspringen, Twitch, Drittanbieter, twitchNachName: false);

    private static Emote EmoteAn(IReadOnlyList<Fragment> fragmente, int index) => EmoteFragmentAn(fragmente, index).Emote;

    private static EmoteFragment EmoteFragmentAn(IReadOnlyList<Fragment> fragmente, int index) => Assert.IsType<EmoteFragment>(fragmente[index]);

    private static Emote Emote(string id, string name, EmoteQuelle quelle, bool nullbreite = false) =>
        new(id, name, quelle, new Uri($"https://cdn.test/{id}/1"), new Uri($"https://cdn.test/{id}/2"), new Uri($"https://cdn.test/{id}/4"), false, nullbreite);
}
