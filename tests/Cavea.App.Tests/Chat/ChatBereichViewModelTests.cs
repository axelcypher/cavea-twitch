using Cavea.App.Chat;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Chat;
using Cavea.Core.Einstellungen;
using Cavea.Core.Twitch;
using NSubstitute;

namespace Cavea.App.Tests.Chat;

public sealed class ChatBereichViewModelTests
{
    private readonly ChatUmgebung _umgebung = new();

    [Fact]
    public void Chat_folgt_dem_Vordergrund_und_tritt_jedem_Chat_genau_einmal_bei()
    {
        var bereich = _umgebung.Bereich();

        bereich.Folgen(TestKanaele.A);
        bereich.Folgen(TestKanaele.B);
        bereich.Folgen(TestKanaele.A);

        Assert.Equal([TestKanaele.A, TestKanaele.B], bereich.Tabs.Select(t => t.Kanal));
        Assert.Same(bereich.Tabs[0], bereich.AktiverTab);
        Assert.True(bereich.Tabs[0].IstAktiv);
        Assert.False(bereich.Tabs[1].IstAktiv);
        Assert.Equal(["1", "2"], _umgebung.Chat.Beitritte);
    }

    [Fact]
    public void Folgen_ohne_Kanal_laesst_den_Chat_wie_er_ist()
    {
        var bereich = _umgebung.Bereich();
        bereich.Folgen(TestKanaele.A);

        bereich.Folgen(null);

        Assert.Same(bereich.Tabs[0], bereich.AktiverTab);
    }

    [Fact]
    public void Mitgeoeffneter_Chat_schliesst_mit_seinem_Stream_ein_manueller_bleibt()
    {
        var bereich = _umgebung.Bereich();
        bereich.Folgen(TestKanaele.A);
        bereich.TabOeffnen(TestKanaele.B);
        bereich.Folgen(TestKanaele.B);

        bereich.StreamGeschlossen(TestKanaele.A.Id);
        bereich.StreamGeschlossen(TestKanaele.B.Id);

        var tab = Assert.Single(bereich.Tabs);
        Assert.Equal(TestKanaele.B, tab.Kanal);
        Assert.False(tab.IstAutomatisch);
        Assert.Equal(["1"], _umgebung.Chat.Austritte);
    }

    [Fact]
    public void Schliessen_eines_Chat_Tabs_verlaesst_den_Chat_und_aktiviert_den_Nachbarn()
    {
        var bereich = _umgebung.Bereich();
        bereich.TabOeffnen(TestKanaele.A);
        bereich.TabOeffnen(TestKanaele.B);
        bereich.TabOeffnen(TestKanaele.C);
        bereich.AktiverTab = bereich.Tabs[1];

        bereich.TabSchliessenCommand.Execute(bereich.Tabs[1]);

        Assert.Equal([TestKanaele.A, TestKanaele.C], bereich.Tabs.Select(t => t.Kanal));
        Assert.Equal(TestKanaele.C, bereich.AktiverTab!.Kanal);
        Assert.Equal(["2"], _umgebung.Chat.Austritte);
    }

    [Fact]
    public void Weiterer_Chat_wird_ueber_den_Dialog_geoeffnet()
    {
        var bereich = _umgebung.Bereich();
        _umgebung.Dialoge.KanalAbfragen(Arg.Any<string>(), Arg.Any<string>()).Returns(TestKanaele.C);

        bereich.ChatOeffnenCommand.Execute(null);

        Assert.Equal(TestKanaele.C, Assert.Single(bereich.Tabs).Kanal);
        Assert.False(bereich.Tabs[0].IstAutomatisch);
    }

    [Fact]
    public void Ereignisse_kommen_gebuendelt_im_richtigen_Tab_an()
    {
        var bereich = _umgebung.Bereich();
        bereich.Folgen(TestKanaele.A);
        bereich.Folgen(TestKanaele.B);

        _umgebung.Chat.Melden(Chatdaten.Nachricht("1", "a1", "für A"));
        _umgebung.Chat.Melden(Chatdaten.Nachricht("2", "b1", "für B"));
        _umgebung.Chat.Melden(Chatdaten.Nachricht("99", "x1", "für niemanden"));

        Assert.All(bereich.Tabs, t => Assert.Empty(t.Zeilen));

        _umgebung.Zeit.Advance(ChatEreignisBuendler.Intervall);

        Assert.Equal("a1", ((NachrichtZeile)Assert.Single(bereich.Tabs[0].Zeilen)).Id);
        Assert.Equal("b1", ((NachrichtZeile)Assert.Single(bereich.Tabs[1].Zeilen)).Id);
    }

    [Fact]
    public void Verbindungszustand_sperrt_die_Eingabe_und_tritt_nach_dem_Verbinden_erneut_bei()
    {
        _umgebung.Chat.ZustandSetzen(VerbindungsZustand.Verbindet);
        _umgebung.Chat.BeitretenFehler = new TwitchFehler("Nicht verbunden.");
        var bereich = _umgebung.Bereich();
        bereich.Folgen(TestKanaele.A);
        Assert.False(bereich.Tabs[0].IstVerbunden);
        Assert.Equal("Chat verbindet …", bereich.VerbindungText);

        _umgebung.Chat.BeitretenFehler = null;
        _umgebung.Chat.ZustandSetzen(VerbindungsZustand.Verbunden);

        Assert.True(bereich.Tabs[0].IstVerbunden);
        Assert.Equal(["1"], _umgebung.Chat.Beitritte);
    }

    [Fact]
    public void Einstellungen_bestimmen_Andockseite_Groesse_Sichtbarkeit_und_Zeitstempel()
    {
        _umgebung.Einstellungen.AendernAsync(
            e => e with { ChatAndockseite = Andockseite.Links, ChatGroesse = 400, ChatSichtbar = false, ZeitstempelAnzeigen = false },
            CancellationToken.None);

        var bereich = _umgebung.Bereich();

        Assert.Equal(Andockseite.Links, bereich.Andockseite);
        Assert.Equal(400, bereich.Groesse);
        Assert.False(bereich.IstSichtbar);
        Assert.False(_umgebung.Darstellung.ZeitstempelAnzeigen);
    }

    [Fact]
    public void Aenderungen_an_Andockseite_Groesse_und_Sichtbarkeit_werden_gespeichert()
    {
        var bereich = _umgebung.Bereich();

        bereich.AndockseiteSetzenCommand.Execute(Andockseite.Unten);
        bereich.Groesse = 512;
        bereich.SichtbarkeitUmschaltenCommand.Execute(null);

        var gespeichert = _umgebung.Einstellungen.Aktuell;
        Assert.Equal(Andockseite.Unten, gespeichert.ChatAndockseite);
        Assert.Equal(512, gespeichert.ChatGroesse);
        Assert.False(gespeichert.ChatSichtbar);
    }

    [Fact]
    public void Nutzerkarte_laedt_das_Profil_und_ihre_Knoepfe_wirken()
    {
        var bereich = _umgebung.Bereich();
        bereich.Folgen(TestKanaele.A);
        var beta = Chatdaten.Nutzer("beta");
        var profil = new TwitchNutzer(beta.Id, "beta", "Beta", null, new DateTimeOffset(2015, 3, 12, 12, 0, 0, TimeSpan.Zero), "Hallo!", null);
        _umgebung.Helix.NutzerNachIdAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()).Returns([profil]);
        var tab = bereich.Tabs[0];
        tab.Verarbeiten([Chatdaten.Nachricht("1", "n1", "Moin", beta)]);

        tab.NutzerkarteCommand.Execute(tab.Zeilen[0]);

        var karte = bereich.Nutzerkarte!;
        Assert.True(bereich.IstNutzerkarteOffen);
        Assert.Equal("Konto erstellt am 12. März 2015", karte.Erstellt);
        Assert.Equal("Hallo!", karte.Beschreibung);
        Assert.Equal("n1", Assert.Single(karte.LetzteNachrichten).Id);

        karte.ErwaehnenCommand.Execute(null);
        Assert.Equal("@Beta ", tab.Eingabe);
        Assert.False(bereich.IstNutzerkarteOffen);

        karte.KanalOeffnenCommand.Execute(null);
        _umgebung.KanalOeffner.Received(1).Oeffnen(profil.AlsKanal());

        karte.FluesternCommand.Execute(null);
        _umgebung.Dialoge.Received(1).FluesternZeigen("beta", "Beta");
    }

    [Fact]
    public void Verlassener_Tab_liest_beim_Zurueckkehren_am_Ende_weiter()
    {
        var bereich = _umgebung.Bereich();
        bereich.Folgen(TestKanaele.A);
        bereich.Tabs[0].IstAutoScrollPausiert = true;

        bereich.Folgen(TestKanaele.B);

        Assert.False(bereich.Tabs[0].IstAutoScrollPausiert);
    }

    [Fact]
    public void Ohne_Anmeldung_ist_der_Chat_gesperrt_und_bietet_die_Anmeldung_an()
    {
        _umgebung.Anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        var bereich = _umgebung.Bereich();

        Assert.False(bereich.IstAngemeldet);
        Assert.Equal("Der Chat braucht eine Twitch-Anmeldung.", bereich.Hinweis);

        bereich.AnmeldenCommand.Execute(null);
        _umgebung.ApiAnmeldung.Received(1).AnmeldenAsync();

        _umgebung.Anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _umgebung.Anmeldung.ZugangGeaendert += Raise.Event();
        Assert.True(bereich.IstAngemeldet);
        Assert.False(bereich.AnmeldenCommand.CanExecute(null));
        bereich.Dispose();
    }

    [Fact]
    public void Gescheitertes_Speichern_der_Andockseite_erscheint_als_Meldung()
    {
        var bereich = _umgebung.Bereich();
        _umgebung.Einstellungen.Schreibfehler = new IOException("Datei gesperrt");

        bereich.Andockseite = Andockseite.Links;

        _umgebung.Dialoge.Received(1).Fehler("Einstellungen", "Andockseite speichern ist fehlgeschlagen: Datei gesperrt");
        bereich.Dispose();
    }

    [Fact]
    public void Aktiven_mittleren_Tab_schliessen_aktiviert_den_rechten_Nachbarn()
    {
        var bereich = _umgebung.Bereich();
        bereich.TabOeffnen(TestKanaele.A);
        bereich.TabOeffnen(TestKanaele.B);
        bereich.TabOeffnen(TestKanaele.C);
        bereich.AktiverTab = bereich.Tabs[1];

        bereich.Tabs[1].SchliessenCommand.Execute(null);

        Assert.True(bereich.HatTabs);
        Assert.Equal(TestKanaele.C, bereich.AktiverTab?.Kanal);
        Assert.True(bereich.AktiverTab!.IstAktiv);
        Assert.Equal(["1", "2", "3"], _umgebung.Chat.Beitritte);
        bereich.Dispose();
    }
}
