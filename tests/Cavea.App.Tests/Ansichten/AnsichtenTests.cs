using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cavea.App.Anmeldung;
using Cavea.App.Bilder;
using Cavea.App.Chat;
using Cavea.App.Fluestern;
using Cavea.App.Gemeinsam;
using Cavea.App.Hauptfenster;
using Cavea.App.Infrastruktur;
using Cavea.App.Kanaele;
using Cavea.App.Konfiguration;
using Cavea.App.Streams;
using Cavea.App.Tests.Hilfen;
using Cavea.App.Tracking;
using Cavea.App.Updates;
using Cavea.App.Web;
using Cavea.App.Yamtrack;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Chat;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Core.Tracking;
using Cavea.Core.Twitch;
using Cavea.Wiedergabe.Schattenplayer;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cavea.App.Tests.Ansichten;

/// <summary>Ansichten auf dem STA-Testthread mit den echten App-Ressourcen: XAML, Vorlagen und Ansichtslogik.</summary>
[Collection(WpfSammlung.Name)]
public sealed class AnsichtenTests
{
    private static readonly string[] Qualitaeten = ["best", "720p60"];

    [Fact]
    public void Ansichten_haben_keine_Bindungsfehler()
    {
        // Nur die Fehler dieses Tests zählen, nicht die früherer Tests auf demselben Thread.
        WpfTestThread.Bindungsfehler.Clear();
        Hauptfenster_laedt_mit_allen_Teilen_und_zeigt_Stream_und_Chat();
        Dialoge_lassen_sich_erzeugen();
        Chatverlauf_setzt_Nachrichten_mit_Badges_Emotes_Erwaehnungen_und_Links();
        MpvHost_wird_beim_Zusammenziehen_und_Tabwechsel_umgehaengt_statt_neu_erzeugt();

        var fehler = WpfTestThread.Bindungsfehler.Distinct().ToList();
        Assert.True(fehler.Count == 0, string.Join(Environment.NewLine, fehler));
    }

    [Fact]
    public void Hauptfenster_laedt_mit_allen_Teilen_und_zeigt_Stream_und_Chat() => WpfTestThread.Ausfuehren(() =>
    {
        var (haupt, _) = HauptViewModelBauen();
        var fenster = new HauptFenster(haupt) { Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            fenster.Show();
            haupt.Streams.Oeffnen(TestKanaele.A);
            fenster.UpdateLayout();

            Assert.Single(Nachfahren<KachelAnsicht>(fenster));
            Assert.Single(Nachfahren<ChatBereichAnsicht>(fenster));
            Assert.Equal("Cavea", fenster.Title);

            haupt.Streams.IstVollbild = true;
            fenster.UpdateLayout();
            Assert.Equal(WindowStyle.None, fenster.WindowStyle);
            Assert.Equal(WindowState.Maximized, fenster.WindowState);

            haupt.Streams.IstVollbild = false;
            Assert.Equal(WindowStyle.SingleBorderWindow, fenster.WindowStyle);
        }
        finally
        {
            fenster.Close();
        }
    });

    [Fact]
    public void Dialoge_lassen_sich_erzeugen() => WpfTestThread.Ausfuehren(() =>
    {
        var einstellungen = new FakeEinstellungen();
        var dialoge = Substitute.For<IDialogDienst>();
        var anmeldung = Substitute.For<ITwitchAnmeldung>();

        // Der Anmeldedialog beginnt beim Laden; hier wartet er, statt mit einem leeren Gerätecode zu scheitern.
        anmeldung.AnmeldungBeginnenAsync(Arg.Any<CancellationToken>()).Returns(new TaskCompletionSource<GeraeteAnmeldung>().Task);
        var profil = Substitute.For<IWebProfil>();
        var browser = Substitute.For<IBrowserStarter>();
        var ui = new SofortUiThread();

        Window[] fenster =
        [
            new EinrichtungFenster(new EinrichtungViewModel(einstellungen, browser, NullLogger<EinrichtungViewModel>.Instance)),
            new AnmeldungFenster(new AnmeldungViewModel(anmeldung, browser, Substitute.For<IZwischenablage>(), NullLogger<AnmeldungViewModel>.Instance)),
            new KanalOeffnenFenster(new KanalOeffnenViewModel(Substitute.For<IKanalAufloeser>(), NullLogger<KanalOeffnenViewModel>.Instance)),
            new KanallisteVerwaltenFenster(new KanallisteVerwaltenViewModel(
                new FakeKanalliste(TestKanaele.A), Substitute.For<IKanalAufloeser>(), new FakeLiveStatus(), ui, NullLogger<KanallisteVerwaltenViewModel>.Instance)),
            new EinstellungenFenster(new EinstellungenViewModel(
                einstellungen, anmeldung, Substitute.For<IApiAnmeldung>(), new WebAnmeldungsStatus(profil, dialoge, NullLogger<WebAnmeldungsStatus>.Instance),
                FakeYamtrack.Scrobbler(), new ZugangsvorgabenQuelle(Zugangsvorgaben.Keine), Substitute.For<IAnmeldedaten>(),
                Substitute.For<IAnmeldedatenSchreiber>(), Substitute.For<IWindowsStart>(), FakeUpdates.Dienst(), browser,
                TimeProvider.System, dialoge, ui,
                NullLogger<EinstellungenViewModel>.Instance)),
            new WertEingabeFenster(new WertEingabeViewModel { Beschriftung = "Twitch-Anwendung: Client-ID" }),
            new FluesternFenster(new FluesternViewModel(Substitute.For<IFluesterDienst>(), ui, NullLogger<FluesternViewModel>.Instance)),
            new WebAnmeldungFenster(new WebAnmeldungViewModel(profil, browser, NullLogger<WebAnmeldungViewModel>.Instance)),
            new KanalpunkteFenster(new KanalpunkteViewModel(profil, browser) { Kanal = TestKanaele.A }),
        ];

        foreach (var f in fenster)
        {
            Assert.NotNull(f.DataContext);
            Assert.NotNull(f.Style);
        }

        // Ohne WebView2-Fenster: die würden beim Anzeigen eine Browser-Laufzeit starten; sie werden nur geschlossen.
        foreach (var f in fenster.Where(f => f is WebAnmeldungFenster or KanalpunkteFenster))
            f.Close();

        foreach (var f in fenster.Where(f => f is not WebAnmeldungFenster and not KanalpunkteFenster))
        {
            f.WindowStartupLocation = WindowStartupLocation.Manual;
            f.Left = -20000;
            f.Top = -20000;
            f.ShowActivated = false;
            f.ShowInTaskbar = false;
            f.Show();
            f.UpdateLayout();
            Assert.True(f.ActualWidth > 0);
            f.Close();
        }
    });

    [Fact]
    public void Stile_lassen_sich_auf_alle_Steuerelemente_anwenden() => WpfTestThread.Ausfuehren(() =>
    {
        var app = Application.Current;
        var tabEintrag = new ListBoxItem { Content = "Tab", Style = (Style)app.FindResource("TabEintrag") };
        ZiehenVerhalten.SetZone(tabEintrag, AblageZone.Darauf);
        var ziehbar = new ListBoxItem { Content = "Kanal", Style = (Style)app.FindResource("ZiehbarerEintrag") };
        ZiehenVerhalten.SetZone(ziehbar, AblageZone.Dahinter);
        var hauptKnopf = new Button { Content = "Haupt", Style = (Style)app.FindResource("HauptKnopf") };
        Themen.SymbolBild.SetVorne(hauptKnopf, Themen.Symbole.Hinzufuegen);
        var titelTab = new ListBoxItem { Content = "Stream", Style = (Style)app.FindResource("TitelTabEintrag"), IsSelected = true };
        var hinweisFeld = new TextBox();
        Eingabehinweis.SetText(hinweisFeld, "Hinweis");
        Themen.SymbolBild.SetVorne(hinweisFeld, Themen.Symbole.Suchen);
        var inhalt = new StackPanel
        {
            Children =
            {
                new Button { Content = "Normal" },
                new Button { Content = "Akzent", Style = (Style)app.FindResource("AkzentKnopf") },
                hauptKnopf,
                new Button { Content = "Geist", Style = (Style)app.FindResource("GeisterKnopf") },
                new Button { Content = "Gefahr", Style = (Style)app.FindResource("GefahrKnopf") },
                new Button { Content = Themen.Symbole.Stumm, Style = (Style)app.FindResource("SymbolKnopf") },
                new Button { Content = "Link", Style = (Style)app.FindResource("LinkKnopf") },
                new Button { Content = "Eintrag", Style = (Style)app.FindResource("EintragKnopf") },
                new Button { Content = Themen.Symbole.Schliessen, Style = (Style)app.FindResource("TabSchliessenKnopf") },
                new System.Windows.Controls.Primitives.ToggleButton { Content = Themen.Symbole.Emoji, Style = (Style)app.FindResource("SymbolUmschalter"), IsChecked = true },
                hinweisFeld,
                new PasswordBox { Password = "geheim" },
                new RadioButton { Content = "Option", IsChecked = true },
                new RadioButton { Content = "Fokus", Style = (Style)app.FindResource("Segment"), IsChecked = true },
                new System.Windows.Controls.Primitives.ToggleButton { Content = "An", Style = (Style)app.FindResource("Schalter"), IsChecked = true },
                new System.Windows.Controls.Primitives.ToggleButton { Content = "Umschalter" },
                new TextBox { AcceptsReturn = true, Text = "mehrzeilig" },
                new CheckBox { Content = "Kästchen", IsChecked = true },
                new ComboBox { ItemsSource = Qualitaeten, SelectedIndex = 0 },
                new ComboBox { IsEditable = true, ItemsSource = Qualitaeten, Text = "best" },
                new Slider { Minimum = 0, Maximum = 100, Value = 40 },
                new ProgressBar { IsIndeterminate = true },
                new ListBox { ItemsSource = Qualitaeten, SelectedIndex = 0 },
                new ListBox { Style = (Style)app.FindResource("TabLeiste"), Items = { tabEintrag } },
                new ListBox { Items = { ziehbar } },
                new ListBox { Style = (Style)app.FindResource("TabLeiste"), Items = { titelTab } },
                new ScrollViewer { Height = 40, Content = new Border { Height = 400, Width = 2000 }, HorizontalScrollBarVisibility = ScrollBarVisibility.Visible },
                new GridSplitter { Height = 4 },
                new Separator(),
            },
        };
        var fenster = new Window
        {
            Content = inhalt, Style = (Style)app.FindResource("FensterStil"), Left = -20000, Top = -20000, Width = 600, Height = 900,
            ShowActivated = false, ShowInTaskbar = false,
        };

        var menue = new ContextMenu { Items = { new MenuItem { Header = "Oben", Items = { new MenuItem { Header = "Unten", IsChecked = true } } }, new Separator() } };
        var tipp = new ToolTip { Content = "Tipp" };
        try
        {
            fenster.Show();
            fenster.UpdateLayout();
            foreach (var element in new Control[] { menue, (MenuItem)menue.Items[0], tipp })
            {
                element.BeginInit();
                element.EndInit();
                element.ApplyTemplate();
                Assert.NotNull(element.Template);
            }

            Assert.All(inhalt.Children.OfType<Control>(), c => Assert.NotNull(c.Template));
        }
        finally
        {
            fenster.Close();
        }
    });

    [Fact]
    public void MpvHost_wird_beim_Zusammenziehen_und_Tabwechsel_umgehaengt_statt_neu_erzeugt() => WpfTestThread.Ausfuehren(() =>
    {
        var fensterFabrik = new FakeMpvFensterFabrik(() => new FakeMpvHost());
        var wiedergaben = new FakeWiedergabeFabrik();
        var streams = new StreamBereichViewModel(wiedergaben, fensterFabrik, new FakeEinstellungen(), new FakeLiveStatus(), new SessionVorrang(NullLogger<SessionVorrang>.Instance),
            Substitute.For<IDialogDienst>(), new SofortUiThread(), TimeProvider.System, NullLogger<StreamBereichViewModel>.Instance);
        var ansicht = new StreamBereichAnsicht { DataContext = streams };
        Layout(ansicht);

        streams.Oeffnen(TestKanaele.A);
        Layout(ansicht);
        var hostA = (FakeMpvHost)fensterFabrik.Erzeugt[0];
        Assert.True(IstSichtbarEingehaengt(hostA, ansicht));

        streams.Oeffnen(TestKanaele.B);
        Layout(ansicht);
        var hostB = (FakeMpvHost)fensterFabrik.Erzeugt[1];
        Assert.True(IstSichtbarEingehaengt(hostB, ansicht));
        Assert.False(IstSichtbarEingehaengt(hostA, ansicht));

        streams.Zusammenziehen(streams.Tabs[1], streams.Tabs[0]);
        Layout(ansicht);
        Assert.True(IstSichtbarEingehaengt(hostA, ansicht));
        Assert.True(IstSichtbarEingehaengt(hostB, ansicht));
        Assert.Equal(2, Nachfahren<KachelAnsicht>(ansicht).Count);

        streams.Loesen(streams.Tabs[0].Streams[1]);
        Layout(ansicht);
        Assert.True(IstSichtbarEingehaengt(hostB, ansicht));

        streams.AktiverTab = streams.Tabs[0];
        Layout(ansicht);
        Assert.True(IstSichtbarEingehaengt(hostA, ansicht));

        Assert.Equal(2, fensterFabrik.Erzeugt.Count);
        Assert.All(wiedergaben.Erzeugt, w => Assert.Single(w.GestartetMit));
        Assert.False(hostA.Entsorgt || hostB.Entsorgt);
    });

    [Fact]
    public void Streamflaeche_uebernimmt_das_Element_von_der_alten_Flaeche() => WpfTestThread.Ausfuehren(() =>
    {
        var host = new FakeMpvHost();
        var alt = new StreamFlaeche { Fenster = host };
        var neu = new StreamFlaeche();

        neu.Fenster = host;

        Assert.Null(alt.Child);
        Assert.Same(host, neu.Child);

        alt.Fenster = null;
        Assert.Same(host, neu.Child);

        neu.Fenster = null;
        Assert.Null(neu.Child);
    });

    [Fact]
    public void Chatverlauf_setzt_Nachrichten_mit_Badges_Emotes_Erwaehnungen_und_Links() => WpfTestThread.Ausfuehren(() =>
    {
        var umgebung = new ChatUmgebung();
        var bereich = umgebung.Bereich();
        var ansicht = new ChatBereichAnsicht { DataContext = bereich };
        bereich.Folgen(TestKanaele.A);
        var emote = Chatdaten.Emote("catJAM");
        var nachricht = Chatdaten.Nachricht("1", "n1", "hi catJAM @beta https://example.org", Chatdaten.Nutzer("alpha", farbe: "#0000FF"),
            fragmente:
            [
                new TextFragment("hi "),
                new EmoteFragment(emote, [Chatdaten.Emote("RainTime", nullbreite: true)]),
                new TextFragment(" "),
                new ErwaehnungFragment("@beta", "beta"),
                new TextFragment(" "),
                new LinkFragment("https://example.org", new Uri("https://example.org")),
            ]) with { Badges = [new Badge("subscriber", "12", "Abonnent seit einem Jahr", new Uri("https://cdn.test/b1"), new Uri("https://cdn.test/b2"))] };
        bereich.BuendelVerarbeiten([nachricht, new Systemmeldung("1", Chatdaten.Zeit, "Willkommen!")]);
        Layout(ansicht, 420, 600);

        var text = Assert.Single(Nachfahren<ChatNachrichtText>(ansicht));
        var inlines = text.Inlines.ToList();
        var badge = Assert.Single(inlines.OfType<InlineUIContainer>(), c => c.Child is BildElement);
        Assert.Equal("Abonnent seit einem Jahr", ((BildElement)badge.Child).ToolTip);
        var emoteMitUeberlagerung = Assert.Single(inlines.OfType<InlineUIContainer>(), c => c.Child is Grid { Children.Count: 2 });
        Assert.Contains("catJAM", (string)((Grid)emoteMitUeberlagerung.Child).ToolTip, StringComparison.Ordinal);
        Assert.Equal(3, inlines.OfType<Hyperlink>().Count());
        var name = inlines.OfType<Hyperlink>().First();
        Assert.True(NamensFarbe.KleinsterKontrast(((SolidColorBrush)name.Foreground).Color, NamensFarbe.Hintergruende) >= NamensFarbe.MindestKontrast);

        bereich.BuendelVerarbeiten([new NachrichtGeloescht("1", Chatdaten.Zeit, "n1")]);
        Assert.Contains(inlines.OfType<Run>(), r => r.TextDecorations == TextDecorations.Strikethrough);
    });

    [Fact]
    public void Strg_L_fokussiert_die_Chat_Eingabe() => WpfTestThread.Ausfuehren(() =>
    {
        var umgebung = new ChatUmgebung();
        var bereich = umgebung.Bereich();
        bereich.Folgen(TestKanaele.A);
        var ansicht = new ChatBereichAnsicht { DataContext = bereich };
        var fenster = new Window { Content = ansicht, Left = -20000, Top = -20000, Width = 400, Height = 500, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            fenster.Show();
            fenster.UpdateLayout();

            Assert.True(ansicht.EingabeFokussieren());
        }
        finally
        {
            fenster.Close();
        }
    });

    [Fact]
    public void Andockgrid_setzt_den_Chat_an_die_gewaehlte_Seite() => WpfTestThread.Ausfuehren(() =>
    {
        var haupt = new Border();
        var chat = new Border();
        var grid = new AndockGrid { Seite = Andockseite.Links, SeitenGroesse = 300 };
        grid.BeginInit();
        grid.Children.Add(haupt);
        grid.Children.Add(chat);
        grid.EndInit();
        Layout(grid, 1000, 600);

        Assert.Equal(300, grid.ColumnDefinitions[0].ActualWidth);
        Assert.Equal(0, Grid.GetColumn(chat));
        Assert.Equal(2, Grid.GetColumn(haupt));

        grid.Seite = Andockseite.Unten;
        Layout(grid, 1000, 600);
        Assert.Equal(300, grid.RowDefinitions[2].ActualHeight);
        Assert.Equal(2, Grid.GetRow(chat));

        grid.SeiteSichtbar = false;
        Layout(grid, 1000, 600);
        Assert.Equal(Visibility.Collapsed, chat.Visibility);
        Assert.Equal(600, haupt.ActualHeight);
    });

    [Fact]
    public void Bildelement_zeigt_2x_Bilder_in_1x_Groesse_und_Ersatztext_bei_Fehlern() => WpfTestThread.Ausfuehren(() =>
    {
        var eintrag = new BildEintrag(new Uri("https://cdn.test/e"), null, null);
        var pixel = new uint[56 * 56];
        var bild = BitmapSource.Create(56, 56, 96, 96, PixelFormats.Pbgra32, null, pixel, 56 * 4);
        bild.Freeze();
        eintrag.Setzen(new BildDaten([bild], null, 56, 56, pixel.Length * 4L));

        var natuerlich = new BildElement { Eintrag = eintrag, Skalierung = 2 };
        natuerlich.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var fest = new BildElement { Eintrag = eintrag, Hoehe = 18 };
        fest.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        var kaputt = new BildEintrag(new Uri("https://cdn.test/kaputt"), null, null);
        kaputt.Setzen(null);
        var ersatz = new BildElement { Eintrag = kaputt, Ersatztext = "KEKW", Hoehe = 28 };
        ersatz.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        Assert.Equal(new Size(28, 28), natuerlich.DesiredSize);
        Assert.Equal(new Size(18, 18), fest.DesiredSize);
        Assert.True(ersatz.DesiredSize.Width > 10);
    });

    internal static (HauptViewModel Haupt, StreamBereichViewModel Streams) HauptViewModelBauen()
    {
        var ui = new SofortUiThread();
        var einstellungen = new FakeEinstellungen();
        var liveStatus = new FakeLiveStatus();
        var dialoge = Substitute.For<IDialogDienst>();
        var anmeldung = ChatUmgebung.AngemeldeteAnmeldung();
        var apiAnmeldung = Substitute.For<IApiAnmeldung>();
        var verwaltung = Substitute.For<ISchattenplayerVerwaltung>();
        verwaltung.Status.Returns([]);
        var planer = Substitute.For<ITrackingPlaner>();
        planer.Planen(Arg.Any<TrackingLage>()).Returns(TrackingZuteilung.Leer);
        var fabrik = new FakeWiedergabeFabrik();
        var vorrang = new SessionVorrang(NullLogger<SessionVorrang>.Instance);
        var kanalliste = new FakeKanalliste(TestKanaele.A);
        var streams = new StreamBereichViewModel(fabrik, new FakeMpvFensterFabrik(() => new FakeMpvHost()), einstellungen, liveStatus, vorrang, dialoge, ui,
            TimeProvider.System, NullLogger<StreamBereichViewModel>.Instance);
        var chat = new ChatUmgebung().Bereich();
        var fluesterDienst = Substitute.For<IFluesterDienst>();
        var haupt = new HauptViewModel(
            streams,
            chat,
            new SeitenleisteViewModel(kanalliste, liveStatus, streams, dialoge, anmeldung, apiAnmeldung, Substitute.For<IProfilbilder>(), new FakeBildCache(),
                einstellungen, ui, TimeProvider.System,
                NullLogger<SeitenleisteViewModel>.Instance),
            new TrackingKoordinator(streams, vorrang, kanalliste, liveStatus, einstellungen, planer, verwaltung, ui, NullLogger<TrackingKoordinator>.Instance),
            new YamtrackKoordinator(streams, liveStatus, FakeYamtrack.Scrobbler(), ui, NullLogger<YamtrackKoordinator>.Instance),
            new AutostartKoordinator(streams, kanalliste, liveStatus, einstellungen, ui, NullLogger<AutostartKoordinator>.Instance),
            new FluesternViewModel(fluesterDienst, ui, NullLogger<FluesternViewModel>.Instance),
            new WebAnmeldungsStatus(Substitute.For<IWebProfil>(), dialoge, NullLogger<WebAnmeldungsStatus>.Instance),
            new UpdateHinweisViewModel(FakeUpdates.Dienst(), ui, dialoge, NullLogger<UpdateHinweisViewModel>.Instance),
            apiAnmeldung,
            anmeldung,
            fabrik,
            dialoge,
            einstellungen,
            ui,
            TimeProvider.System,
            NullLogger<HauptViewModel>.Instance);
        haupt.Starten();
        return (haupt, streams);
    }

    private static void Layout(FrameworkElement element, double breite = 1280, double hoehe = 720)
    {
        element.Measure(new Size(breite, hoehe));
        element.Arrange(new Rect(0, 0, breite, hoehe));
        element.UpdateLayout();
    }

    private static bool IstSichtbarEingehaengt(UIElement host, DependencyObject wurzel)
    {
        if (VisualTreeHelper.GetParent(host) is not StreamFlaeche flaeche)
            return false;

        DependencyObject? element = flaeche;
        while (element is not null)
        {
            if (element == wurzel)
                return true;
            element = VisualTreeHelper.GetParent(element);
        }

        return false;
    }

    private static List<T> Nachfahren<T>(DependencyObject wurzel)
        where T : DependencyObject
    {
        var gefunden = new List<T>();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(wurzel); i++)
        {
            var kind = VisualTreeHelper.GetChild(wurzel, i);
            if (kind is T treffer)
                gefunden.Add(treffer);
            gefunden.AddRange(Nachfahren<T>(kind));
        }

        return gefunden;
    }
}
