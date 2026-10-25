using Cavea.App.Chat;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Chat;
using Cavea.Core.Emotes;
using Cavea.Core.Twitch;
using NSubstitute;

namespace Cavea.App.Tests.Chat;

public sealed class ChatTabViewModelTests
{
    private readonly ChatUmgebung _umgebung = new();

    [Fact]
    public void Puffer_begrenzt_den_Verlauf_und_aelteste_Zeilen_fallen_heraus()
    {
        var tab = _umgebung.Tab(TestKanaele.A, puffer: 50);

        for (var i = 0; i < 60; i++)
            tab.Verarbeiten([Chatdaten.Nachricht("1", $"n{i}", $"Nachricht {i}")]);

        Assert.Equal(50, tab.Zeilen.Count);
        Assert.Equal("n10", ((NachrichtZeile)tab.Zeilen[0]).Id);
        Assert.Equal("n59", ((NachrichtZeile)tab.Zeilen[^1]).Id);
    }

    [Fact]
    public void Ein_Buendel_mit_mehr_Nachrichten_als_Puffer_erzeugt_nur_die_neuesten_Zeilen()
    {
        var tab = _umgebung.Tab(TestKanaele.A, puffer: 50);

        tab.Verarbeiten(Enumerable.Range(0, 120).Select(i => (ChatEreignis)Chatdaten.Nachricht("1", $"n{i}", "x")).ToList());

        Assert.Equal(50, tab.Zeilen.Count);
        Assert.Equal("n70", ((NachrichtZeile)tab.Zeilen[0]).Id);
    }

    [Fact]
    public void Waehrend_der_Pause_waechst_der_Verlauf_bis_zum_doppelten_Puffer_und_zaehlt_neue_Nachrichten()
    {
        var tab = _umgebung.Tab(TestKanaele.A, puffer: 50);
        tab.Verarbeiten(Enumerable.Range(0, 50).Select(i => (ChatEreignis)Chatdaten.Nachricht("1", $"a{i}", "x")).ToList());
        tab.IstAutoScrollPausiert = true;

        tab.Verarbeiten(Enumerable.Range(0, 70).Select(i => (ChatEreignis)Chatdaten.Nachricht("1", $"b{i}", "x")).ToList());

        Assert.Equal(100, tab.Zeilen.Count);
        Assert.Equal(70, tab.NeueNachrichten);
        Assert.Equal("70 neue Nachrichten ↓", tab.NeueNachrichtenText);

        tab.NeueNachrichtenAnzeigenCommand.Execute(null);

        Assert.False(tab.IstAutoScrollPausiert);
        Assert.Equal(0, tab.NeueNachrichten);
        Assert.Equal(50, tab.Zeilen.Count);
        Assert.Equal("b69", ((NachrichtZeile)tab.Zeilen[^1]).Id);
    }

    [Fact]
    public void Geloeschte_Nachricht_wird_markiert()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        tab.Verarbeiten([Chatdaten.Nachricht("1", "n1", "bleibt"), Chatdaten.Nachricht("1", "n2", "weg")]);

        tab.Verarbeiten([new NachrichtGeloescht("1", Chatdaten.Zeit, "n2")]);

        Assert.False(((NachrichtZeile)tab.Zeilen[0]).IstGeloescht);
        Assert.True(((NachrichtZeile)tab.Zeilen[1]).IstGeloescht);
        Assert.Contains("(gelöscht)", tab.Zeilen[1].Barrierefreitext, StringComparison.Ordinal);
    }

    [Fact]
    public void Loeschen_und_Nachricht_im_selben_Buendel_markiert_sie_trotzdem()
    {
        var tab = _umgebung.Tab(TestKanaele.A);

        tab.Verarbeiten([Chatdaten.Nachricht("1", "n1", "kurzlebig"), new NachrichtGeloescht("1", Chatdaten.Zeit, "n1")]);

        Assert.True(((NachrichtZeile)Assert.Single(tab.Zeilen)).IstGeloescht);
    }

    [Fact]
    public void Timeout_markiert_alle_Nachrichten_des_Nutzers_und_meldet_die_Sperre()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        var stoerer = Chatdaten.Nutzer("stoerer");
        tab.Verarbeiten(
        [
            Chatdaten.Nachricht("1", "n1", "eins", stoerer),
            Chatdaten.Nachricht("1", "n2", "anderer"),
            Chatdaten.Nachricht("1", "n3", "zwei", stoerer),
        ]);

        tab.Verarbeiten([new ChatGeleert("1", Chatdaten.Zeit, stoerer.Id, stoerer.Login, TimeSpan.FromMinutes(10))]);

        var nachrichten = tab.Zeilen.OfType<NachrichtZeile>().ToList();
        Assert.Equal([true, false, true], nachrichten.Select(n => n.IstGeloescht));
        Assert.Equal("stoerer wurde für 10 Min. gesperrt.", ((SystemZeile)tab.Zeilen[^1]).Text);
    }

    [Fact]
    public void Bann_ohne_Dauer_wird_als_dauerhaft_gemeldet() =>
        Assert.Equal("troll wurde dauerhaft gebannt.", ChatTabViewModel.Sperrtext(new ChatGeleert("1", Chatdaten.Zeit, "9", "troll", null)));

    [Fact]
    public void Leeren_ohne_Nutzer_leert_den_ganzen_Chat()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        tab.Verarbeiten([Chatdaten.Nachricht("1", "n1", "a"), Chatdaten.Nachricht("1", "n2", "b")]);

        tab.Verarbeiten([new ChatGeleert("1", Chatdaten.Zeit, null, null, null), Chatdaten.Nachricht("1", "n3", "danach")]);

        Assert.Equal(2, tab.Zeilen.Count);
        Assert.IsType<SystemZeile>(tab.Zeilen[0]);
        Assert.Equal("n3", ((NachrichtZeile)tab.Zeilen[1]).Id);

        // Gelöschte Zeilen sind auch für spätere Löschungen vergessen.
        tab.Verarbeiten([new NachrichtGeloescht("1", Chatdaten.Zeit, "n1")]);
        Assert.Equal(2, tab.Zeilen.Count);
    }

    [Fact]
    public void Hinweise_Systemmeldungen_und_Raumstatus_werden_angezeigt()
    {
        var tab = _umgebung.Tab(TestKanaele.A);

        tab.Verarbeiten(
        [
            new ChatHinweis("1", Chatdaten.Zeit, "raid", "50 Zuschauer kommen von Beta", null),
            new Systemmeldung("1", Chatdaten.Zeit, "Dieser Raum ist im Langsammodus."),
            new RaumStatus("1", Chatdaten.Zeit, true, false, TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(30), false),
        ]);

        Assert.Equal("50 Zuschauer kommen von Beta", ((HinweisZeile)tab.Zeilen[0]).Systemtext);
        Assert.Equal("Dieser Raum ist im Langsammodus.", ((SystemZeile)tab.Zeilen[1]).Text);
        Assert.Equal("Nur Emotes · Nur Follower (ab 10 Min.) · Langsammodus 30 Sek.", tab.RaumModi);
    }

    [Fact]
    public void Antworten_und_Aktionen_werden_fuer_die_Anzeige_aufbereitet()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        var antwort = new Antwortbezug("n0", "beta", "Beta", "Wie geht's?");

        tab.Verarbeiten(
        [
            Chatdaten.Nachricht("1", "n1", "Gut!", antwort: antwort),
            Chatdaten.Nachricht("1", "n2", "tanzt", aktion: true),
        ]);

        var (erste, zweite) = ((NachrichtZeile)tab.Zeilen[0], (NachrichtZeile)tab.Zeilen[1]);
        Assert.Equal("↪ @Beta: Wie geht's?", erste.Antwortzeile);
        Assert.True(zweite.IstAktion);
    }

    [Fact]
    public void Abweichender_Anzeigename_bekommt_den_Login_in_Klammern() =>
        Assert.Equal("ユーザー (user123)", ChatZeilenFabrik.AnzeigeName("user123", "ユーザー"));

    [Fact]
    public async Task Senden_schickt_Text_und_Antwortbezug_und_leert_die_Eingabe()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        tab.Verarbeiten([Chatdaten.Nachricht("1", "n1", "Frage?")]);
        tab.AntwortenCommand.Execute(tab.Zeilen[0]);
        tab.Eingabe = "  Antwort  ";

        await tab.SendenCommand.ExecuteAsync(null);

        Assert.Equal(("1", "Antwort", "n1"), Assert.Single(_umgebung.Chat.Gesendet));
        Assert.Equal(string.Empty, tab.Eingabe);
        Assert.Null(tab.AntwortAuf);
    }

    [Fact]
    public async Task Fehler_beim_Senden_erscheint_im_Chat_und_die_Eingabe_bleibt()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        _umgebung.Chat.SendenFehler = new TwitchFehler("Du bist in diesem Chat gesperrt.");
        tab.Eingabe = "Hallo";

        await tab.SendenCommand.ExecuteAsync(null);

        Assert.Equal("Hallo", tab.Eingabe);
        Assert.Equal("Nachricht wurde nicht gesendet: Du bist in diesem Chat gesperrt.", ((SystemZeile)Assert.Single(tab.Zeilen)).Text);
    }

    [Fact]
    public void Senden_ist_nur_verbunden_und_mit_hoechstens_500_Zeichen_moeglich()
    {
        var tab = _umgebung.Tab(TestKanaele.A);

        tab.Eingabe = "Hallo";
        Assert.True(tab.SendenCommand.CanExecute(null));

        tab.Eingabe = new string('a', 501);
        Assert.False(tab.SendenCommand.CanExecute(null));
        Assert.True(tab.IstZuLang);
        Assert.Equal("501/500", tab.ZeichenText);

        tab.Eingabe = "Hallo";
        tab.IstVerbunden = false;
        Assert.False(tab.SendenCommand.CanExecute(null));
        Assert.Equal("Chat ist nicht verbunden …", tab.Eingabehinweis);
    }

    [Fact]
    public void Antwortmodus_laesst_sich_abbrechen_und_Esc_bleibt_sonst_frei()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        tab.Verarbeiten([Chatdaten.Nachricht("1", "n1", "Frage?", Chatdaten.Nutzer("beta"))]);
        Assert.False(tab.AntwortAbbrechenCommand.CanExecute(null));

        tab.AntwortenCommand.Execute(tab.Zeilen[0]);

        Assert.Equal("Antwort an @Beta: Frage?", tab.Antworttext);
        Assert.Equal(1, tab.EingabeFokusAnfrage);
        Assert.True(tab.AntwortAbbrechenCommand.CanExecute(null));

        tab.AntwortAbbrechenCommand.Execute(null);
        Assert.Null(tab.AntwortAuf);
    }

    [Fact]
    public void Kontextmenue_kopiert_Text_und_erwaehnt_den_Nutzer()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        tab.Verarbeiten([Chatdaten.Nachricht("1", "n1", "Kopier mich", Chatdaten.Nutzer("beta"))]);
        tab.Eingabe = "Hey";

        tab.TextKopierenCommand.Execute(tab.Zeilen[0]);
        tab.ErwaehnenCommand.Execute(tab.Zeilen[0]);

        _umgebung.Zwischenablage.Received(1).TextSetzen("Kopier mich");
        Assert.Equal("Hey @Beta ", tab.Eingabe);
    }

    [Fact]
    public void Links_oeffnen_sich_im_Browser()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        var ziel = new Uri("https://example.org/");

        tab.LinkOeffnenCommand.Execute(ziel);

        _umgebung.Browser.Received(1).Oeffnen(ziel);
    }

    [Fact]
    public void Tab_vervollstaendigt_Emotes_des_Kanals()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        _umgebung.Chat.Emotes.AddRange([Chatdaten.Emote("KEKW"), Chatdaten.Emote("Kappa", EmoteQuelle.Twitch), Chatdaten.Emote("KappaPride", EmoteQuelle.Twitch)]);

        var erstes = tab.Vervollstaendigen("lol kap", 7, rueckwaerts: false);
        var zweites = tab.Vervollstaendigen(erstes!.Value.Text, erstes.Value.Einfuegemarke, rueckwaerts: false);

        Assert.Equal("lol Kappa ", erstes.Value.Text);
        Assert.Equal("lol KappaPride ", zweites!.Value.Text);
    }

    [Fact]
    public void Tab_mit_At_vervollstaendigt_zuletzt_aktive_Chatter_zuerst()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        tab.Verarbeiten(
        [
            Chatdaten.Nachricht("1", "n1", "x", Chatdaten.Nutzer("bernd")),
            Chatdaten.Nachricht("1", "n2", "x", Chatdaten.Nutzer("berta")),
            Chatdaten.Nachricht("1", "n3", "x", Chatdaten.Nutzer("anna")),
        ]);

        Assert.Equal(["@Berta", "@Bernd"], tab.KandidatenFuer("@ber"));
        Assert.Equal("Hallo @Berta ", tab.Vervollstaendigen("Hallo @be", 9, rueckwaerts: false)!.Value.Text);
    }

    [Fact]
    public void Emote_Auswahl_gruppiert_nach_Quelle_sucht_und_fuegt_ein()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        _umgebung.Chat.Emotes.AddRange(
        [
            Chatdaten.Emote("Kappa", EmoteQuelle.Twitch),
            Chatdaten.Emote("catJAM", EmoteQuelle.SiebenTv),
            Chatdaten.Emote("OMEGALUL", EmoteQuelle.Bttv),
        ]);
        var auswahl = tab.EmoteAuswahl;

        auswahl.IstOffen = true;
        Assert.Equal(["Twitch (1)", "7TV (1)", "BTTV (1)"], auswahl.Zeilen.OfType<EmoteGruppenKopf>().Select(k => k.Titel));

        auswahl.Suche = "jam";
        var reihe = Assert.Single(auswahl.Zeilen.OfType<EmoteReihe>());
        auswahl.AuswaehlenCommand.Execute(Assert.Single(reihe.Eintraege));

        Assert.Equal("catJAM ", tab.Eingabe);
        Assert.Equal(1, tab.EingabeFokusAnfrage);
    }

    [Fact]
    public async Task Beitreten_scheitert_sichtbar_und_wird_spaeter_wiederholt()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        _umgebung.Chat.BeitretenFehler = new TwitchFehler("Nicht verbunden.");

        await tab.BeitretenAsync();

        Assert.True(tab.BrauchtBeitritt);
        Assert.Contains("Beitritt zum Chat fehlgeschlagen", ((SystemZeile)Assert.Single(tab.Zeilen)).Text, StringComparison.Ordinal);

        _umgebung.Chat.BeitretenFehler = null;
        await tab.BeitretenAsync();
        Assert.False(tab.BrauchtBeitritt);
        await tab.VerlassenAsync();
        Assert.Equal(["1"], _umgebung.Chat.Austritte);
    }

    [Fact]
    public void Nutzerkarte_bekommt_die_letzten_Nachrichten_des_Nutzers()
    {
        var tab = _umgebung.Tab(TestKanaele.A);
        var beta = Chatdaten.Nutzer("beta");
        tab.Verarbeiten(
        [
            Chatdaten.Nachricht("1", "n1", "eins", beta),
            Chatdaten.Nachricht("1", "n2", "fremd"),
            Chatdaten.Nachricht("1", "n3", "zwei", beta),
        ]);

        var letzte = tab.LetzteNachrichtenVon(beta.Id, beta.Login, 20);

        Assert.Equal(["n1", "n3"], letzte.Select(n => n.Id));
    }
}
