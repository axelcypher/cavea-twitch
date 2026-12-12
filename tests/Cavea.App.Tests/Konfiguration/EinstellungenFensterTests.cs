using System.Windows;
using System.Windows.Threading;
using Cavea.App.Anmeldung;
using Cavea.App.Infrastruktur;
using Cavea.App.Konfiguration;
using Cavea.App.Tests.Hilfen;
using Cavea.App.Web;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Twitch;
using Cavea.Wiedergabe.Schattenplayer;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cavea.App.Tests.Konfiguration;

/// <summary>Navigation des Einstellungsfensters: Sprung zum Abschnitt und Markierung beim Blättern.</summary>
[Collection(WpfSammlung.Name)]
public sealed class EinstellungenFensterTests
{
    [Fact]
    public void Bereich_waehlen_springt_zum_Abschnitt_und_Blaettern_markiert_den_Bereich() => WpfTestThread.Ausfuehren(() =>
    {
        var fenster = Fenster();
        try
        {
            fenster.Show();
            Abarbeiten();
            Assert.Equal(0, fenster.Navigation.SelectedIndex);
            Assert.True(fenster.Bildlauf.ScrollableHeight > 0);

            // Sprung: Der Abschnitt steht oben, die Auswahl bleibt beim gewählten Bereich.
            fenster.Navigation.SelectedIndex = 1;
            Abarbeiten();
            var twitch = fenster.AbschnittTwitch.TransformToAncestor(fenster.Seiteninhalt).Transform(new Point(0, 0)).Y;
            Assert.Equal(twitch, fenster.Bildlauf.VerticalOffset, 0.5);
            Assert.Equal(1, fenster.Navigation.SelectedIndex);

            // Ganz unten gilt der letzte Bereich.
            fenster.Bildlauf.ScrollToBottom();
            Abarbeiten();
            Assert.Equal(fenster.Navigation.Items.Count - 1, fenster.Navigation.SelectedIndex);

            // Zurück nach oben: wieder der erste Bereich.
            fenster.Bildlauf.ScrollToTop();
            Abarbeiten();
            Assert.Equal(0, fenster.Navigation.SelectedIndex);
        }
        finally
        {
            fenster.Close();
        }
    });

    /// <summary>Lässt Layout und Bildlaufereignisse abarbeiten.</summary>
    private static void Abarbeiten()
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    }

    private static EinstellungenFenster Fenster()
    {
        var einstellungen = new FakeEinstellungen();
        var dialoge = Substitute.For<IDialogDienst>();
        var anmeldung = Substitute.For<ITwitchAnmeldung>();
        var profil = Substitute.For<IWebProfil>();
        var browser = Substitute.For<IBrowserStarter>();
        var viewModel = new EinstellungenViewModel(
            einstellungen, anmeldung, Substitute.For<IApiAnmeldung>(), new WebAnmeldungsStatus(profil, dialoge, NullLogger<WebAnmeldungsStatus>.Instance),
            FakeYamtrack.Scrobbler(), new ZugangsvorgabenQuelle(Zugangsvorgaben.Keine), Substitute.For<IAnmeldedaten>(),
            Substitute.For<IAnmeldedatenSchreiber>(), Substitute.For<IWindowsStart>(), FakeUpdates.Dienst(), browser,
            TimeProvider.System, dialoge, new SofortUiThread(),
            NullLogger<EinstellungenViewModel>.Instance);
        return new EinstellungenFenster(viewModel)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            Height = 600,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
    }
}
