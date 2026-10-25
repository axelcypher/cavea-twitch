using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cavea.App.Chat;
using Cavea.App.Gemeinsam;
using Cavea.App.Infrastruktur;
using Cavea.App.Streams;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Kanaele;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cavea.App.Tests.Ansichten;

/// <summary>
/// Verhalten der echten Ansichten mit gebundenen ViewModels: Tab-Leisten (Schließen, Überlauf), Auto-Scroll und
/// Freigabe bei gebundener Oberfläche.
/// </summary>
[Collection(WpfSammlung.Name)]
public sealed class OberflaechenTests
{
    private static readonly string[] FuenfKanaele = ["erster_kanal", "zweiter_kanal", "dritter_kanal", "vierter_kanal", "fuenfter_kanal"];

    [Fact]
    public Task Aktiven_mittleren_Stream_Tab_schliessen_mit_gebundener_Tab_Leiste() => WpfTestThread.AusfuehrenAsync(async () =>
    {
        var streams = Streams();
        var leiste = new StreamTabLeiste { DataContext = streams };
        var fenster = Fenster(leiste, 900, 60);
        try
        {
            streams.Oeffnen(TestKanaele.A);
            streams.Oeffnen(TestKanaele.B);
            streams.Oeffnen(TestKanaele.C);
            streams.AktiverTab = streams.Tabs[1];
            Abarbeiten();

            // Wie ein Klick auf das Schließen-Kreuz im Tab.
            streams.Tabs[1].SchliessenCommand.Execute(null);
            Abarbeiten();

            Assert.True(streams.HatTabs);
            Assert.Equal(2, streams.Tabs.Count);
            Assert.Same(streams.Tabs[1], streams.AktiverTab);
            Assert.Same(streams.AktiverTab, leiste.Liste.SelectedItem);
            Assert.Equal(TestKanaele.C, streams.VordergrundStream?.Kanal);
            Assert.Single(streams.AlleStreams, s => s.IstHoerbar);
        }
        finally
        {
            fenster.Close();
            await streams.DisposeAsync();
        }
    });

    [Fact]
    public Task Aktiven_mittleren_Chat_Tab_schliessen_mit_gebundener_Ansicht() => WpfTestThread.AusfuehrenAsync(() =>
    {
        var bereich = new ChatUmgebung().Bereich();
        var fenster = Fenster(new ChatBereichAnsicht { DataContext = bereich }, 420, 600);
        try
        {
            bereich.TabOeffnen(TestKanaele.A);
            bereich.TabOeffnen(TestKanaele.B);
            bereich.TabOeffnen(TestKanaele.C);
            bereich.AktiverTab = bereich.Tabs[1];
            Abarbeiten();

            bereich.TabSchliessenCommand.Execute(bereich.Tabs[1]);
            Abarbeiten();

            Assert.True(bereich.HatTabs);
            Assert.Equal(TestKanaele.C, bereich.AktiverTab?.Kanal);
            Assert.True(bereich.AktiverTab!.IstAktiv);
            Assert.Same(bereich.AktiverTab, ChatTabListe(fenster).SelectedItem);
        }
        finally
        {
            fenster.Close();
            bereich.Dispose();
        }

        return Task.CompletedTask;
    });

    [Fact]
    public Task Ohne_Chat_Tab_zeigt_der_Chat_Bereich_nur_den_Hinweis() => WpfTestThread.AusfuehrenAsync(() =>
    {
        var bereich = new ChatUmgebung().Bereich();
        var ansicht = new ChatBereichAnsicht { DataContext = bereich };
        var fenster = Fenster(ansicht, 420, 600);
        var inhalt = (FrameworkElement)ansicht.FindName("Inhalt");
        try
        {
            Abarbeiten();
            Assert.False(inhalt.IsVisible);
            Assert.DoesNotContain(Nachfahren<TextBox>(fenster), eingabe => eingabe.IsVisible);
            Assert.True(KeinChatHinweis(fenster).IsVisible);

            bereich.TabOeffnen(TestKanaele.A);
            Abarbeiten();
            Assert.True(inhalt.IsVisible);
            Assert.Contains(Nachfahren<TextBox>(fenster), eingabe => eingabe.IsVisible);
            Assert.False(KeinChatHinweis(fenster).IsVisible);

            bereich.TabSchliessenCommand.Execute(bereich.Tabs[0]);
            Abarbeiten();
            Assert.False(inhalt.IsVisible);
            Assert.DoesNotContain(Nachfahren<Button>(fenster), knopf => knopf.IsVisible && AutomationProperties.GetName(knopf) == "Antwort abbrechen (Esc)");
            Assert.True(KeinChatHinweis(fenster).IsVisible);
        }
        finally
        {
            fenster.Close();
            bereich.Dispose();
        }

        return Task.CompletedTask;
    });

    private static TextBlock KeinChatHinweis(Window fenster) =>
        Nachfahren<TextBlock>(fenster).Single(text => text.Text.StartsWith("Kein Chat geöffnet", StringComparison.Ordinal));

    [Fact]
    public Task Chat_Tab_laesst_sich_mit_Strg_F4_ueber_die_Tastenbelegung_schliessen() => WpfTestThread.AusfuehrenAsync(() =>
    {
        var bereich = new ChatUmgebung().Bereich();
        var ansicht = new ChatBereichAnsicht { DataContext = bereich };
        var fenster = Fenster(ansicht, 420, 600);
        try
        {
            bereich.TabOeffnen(TestKanaele.A);
            bereich.TabOeffnen(TestKanaele.B);
            Abarbeiten();

            var bindung = ansicht.InputBindings.OfType<KeyBinding>().Single(b => b.Key == Key.F4 && b.Modifiers == ModifierKeys.Control);
            bindung.Command.Execute(bindung.CommandParameter);
            Abarbeiten();

            Assert.Equal(TestKanaele.A, Assert.Single(bereich.Tabs).Kanal);
            Assert.Same(bereich.Tabs[0], bereich.AktiverTab);
        }
        finally
        {
            fenster.Close();
            bereich.Dispose();
        }

        return Task.CompletedTask;
    });

    [Fact]
    public Task Freigabe_auf_dem_UI_Thread_und_danach_auf_einem_Pool_Thread_bei_gebundener_Oberflaeche() => WpfTestThread.AusfuehrenAsync(async () =>
    {
        var fensterFabrik = new FakeMpvFensterFabrik(() => new FakeMpvHost());
        var streams = Streams(fensterFabrik);
        var fenster = Fenster(new StreamBereichAnsicht { DataContext = streams }, 1000, 600);
        try
        {
            streams.Oeffnen(TestKanaele.A);
            streams.Oeffnen(TestKanaele.B);
            streams.Zusammenziehen(streams.Tabs[1], streams.Tabs[0]);
            streams.Oeffnen(TestKanaele.C);
            Abarbeiten();

            // Wie HauptViewModel.BeendenAsync beim Herunterfahren: auf dem UI-Thread, die Ansicht ist noch gebunden.
            await streams.DisposeAsync();
            Abarbeiten();

            // Danach gibt der Container auf einem Pool-Thread erneut frei; das darf nichts an der Oberfläche anrühren.
            var fehler = await Record.ExceptionAsync(() => Task.Run(async () => await streams.DisposeAsync(), TestContext.Current.CancellationToken));

            Assert.Null(fehler);
            Assert.Empty(streams.Tabs);
            Assert.All(fensterFabrik.Erzeugt, f => Assert.True(((FakeMpvHost)f).Entsorgt));
        }
        finally
        {
            fenster.Close();
        }
    });

    [Fact]
    public Task Viele_Chat_Tabs_in_schmalem_Chat_der_aktive_bleibt_sichtbar() => WpfTestThread.AusfuehrenAsync(() =>
    {
        var bereich = new ChatUmgebung().Bereich();
        var fenster = Fenster(new ChatBereichAnsicht { DataContext = bereich }, 340, 600);
        try
        {
            foreach (var login in FuenfKanaele)
                bereich.TabOeffnen(new Kanal(login, login, login));
            Abarbeiten();

            var liste = ChatTabListe(fenster);
            var bildlauf = Nachfahren<ScrollViewer>(liste).First();
            Assert.True(bildlauf.ScrollableWidth > 0, "Fünf Tabs passen nicht in 340 px; die Leiste muss scrollen.");
            Assert.True(IstSichtbar(liste, bereich.AktiverTab!, bildlauf), "Der zuletzt geöffnete Tab ist zu sehen.");

            bereich.AktiverTab = bereich.Tabs[0];
            Abarbeiten();
            Assert.True(IstSichtbar(liste, bereich.Tabs[0], bildlauf), "Nach dem Wechsel auf den ersten Tab ist er zu sehen.");
        }
        finally
        {
            fenster.Close();
            bereich.Dispose();
        }

        return Task.CompletedTask;
    });

    [Fact]
    public Task Mausrad_scrollt_die_Stream_Tab_Leiste_waagerecht() => WpfTestThread.AusfuehrenAsync(async () =>
    {
        var streams = Streams();
        var leiste = new StreamTabLeiste { DataContext = streams };
        var fenster = Fenster(leiste, 300, 60);
        try
        {
            foreach (var kanal in new[] { TestKanaele.A, TestKanaele.B, TestKanaele.C, TestKanaele.D })
                streams.Oeffnen(kanal);
            streams.AktiverTab = streams.Tabs[0];
            Abarbeiten();
            var bildlauf = Nachfahren<ScrollViewer>(leiste.Liste).First();
            Assert.True(bildlauf.ScrollableWidth > 0);
            Assert.Equal(0, bildlauf.HorizontalOffset);

            leiste.Liste.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -Mouse.MouseWheelDeltaForOneLine)
            {
                RoutedEvent = UIElement.PreviewMouseWheelEvent,
            });
            Abarbeiten();

            Assert.True(bildlauf.HorizontalOffset > 0);
        }
        finally
        {
            fenster.Close();
            await streams.DisposeAsync();
        }
    });

    [Fact]
    public Task Auto_Scroll_folgt_neuen_Eintraegen_pausiert_beim_Hochscrollen_und_springt_danach_ans_Ende() => WpfTestThread.AusfuehrenAsync(() =>
    {
        var eintraege = new ObservableCollection<string>(Enumerable.Range(1, 60).Select(i => $"Zeile {i}"));
        var liste = new ListBox { ItemsSource = eintraege };
        AutoScrollVerhalten.SetAktiv(liste, true);
        var fenster = Fenster(liste, 300, 200);
        try
        {
            Abarbeiten();
            var bildlauf = Nachfahren<ScrollViewer>(liste).First();
            Assert.True(bildlauf.ScrollableHeight > 0);
            Assert.True(AmEnde(bildlauf), "Beim Laden steht die Liste am Ende.");

            eintraege.Add("neu");
            Abarbeiten();
            Assert.True(AmEnde(bildlauf), "Neue Einträge holen die Liste ans Ende.");
            Assert.False(AutoScrollVerhalten.GetIstPausiert(liste));

            // Der Nutzer scrollt hoch: pausiert, neue Einträge reißen ihn nicht mehr weg.
            bildlauf.ScrollToVerticalOffset(0);
            Abarbeiten();
            Assert.True(AutoScrollVerhalten.GetIstPausiert(liste));
            eintraege.Add("noch neuer");
            Abarbeiten();
            Assert.Equal(0, bildlauf.VerticalOffset);

            // Das ViewModel hebt die Pause auf (etwa über „Zu neuen Nachrichten“): zurück ans Ende.
            AutoScrollVerhalten.SetIstPausiert(liste, false);
            Abarbeiten();
            Assert.True(AmEnde(bildlauf));
        }
        finally
        {
            fenster.Close();
        }

        return Task.CompletedTask;
    });

    private static StreamBereichViewModel Streams(FakeMpvFensterFabrik? fensterFabrik = null)
    {
        var streams = new StreamBereichViewModel(
            new FakeWiedergabeFabrik(), fensterFabrik ?? new FakeMpvFensterFabrik(), new FakeEinstellungen(), new FakeLiveStatus(),
            new SessionVorrang(NullLogger<SessionVorrang>.Instance), Substitute.For<IDialogDienst>(), new SofortUiThread(),
            TimeProvider.System, NullLogger<StreamBereichViewModel>.Instance);
        streams.Starten();
        return streams;
    }

    private static Window Fenster(FrameworkElement inhalt, double breite, double hoehe)
    {
        var fenster = new Window
        {
            Content = inhalt, Width = breite, Height = hoehe, Left = -20000, Top = -20000, WindowStyle = WindowStyle.None,
            ShowActivated = false, ShowInTaskbar = false, SizeToContent = SizeToContent.Manual,
        };
        fenster.Show();
        Abarbeiten();
        return fenster;
    }

    /// <summary>Lässt den Dispatcher Layout und eingereihte Aufgaben (bis Hintergrund) abarbeiten.</summary>
    private static void Abarbeiten()
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    }

    private static ListBox ChatTabListe(DependencyObject wurzel) =>
        Nachfahren<ListBox>(wurzel).Single(l => AutomationProperties.GetName(l) == "Chat-Tabs");

    private static bool AmEnde(ScrollViewer bildlauf) => bildlauf.VerticalOffset >= bildlauf.ScrollableHeight - 1;

    /// <summary>Ob der Tab-Eintrag vollständig im sichtbaren Bereich der Leiste liegt.</summary>
    private static bool IstSichtbar(ListBox liste, object eintrag, ScrollViewer bildlauf)
    {
        if (liste.ItemContainerGenerator.ContainerFromItem(eintrag) is not FrameworkElement container || !container.IsVisible)
            return false;

        var bereich = container.TransformToAncestor(bildlauf).TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
        return bereich.Left >= -0.5 && bereich.Right <= bildlauf.ViewportWidth + 0.5;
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
