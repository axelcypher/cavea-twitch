using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Cavea.App.Gemeinsam;
using Cavea.App.Hauptfenster;
using Cavea.App.Tests.Hilfen;

namespace Cavea.App.Tests.Ansichten;

/// <summary>Hauptfenster ohne Windows-Titelleiste: Rahmen, Ziehfläche, Snap-Layout am Maximieren-Knopf, Vollbild.</summary>
[Collection(WpfSammlung.Name)]
public sealed class FensterrahmenTests
{
    private const int HtClient = 1;
    private const int HtCaption = 2;
    private const int HtMaxButton = 9;

    [Fact]
    public void Ueberstand_eines_maximierten_Fensters_wird_zum_Rand()
    {
        var client = new Fensterrahmen.Bildschirmrechteck(-8, -8, 1928, 1040);
        var arbeitsbereich = new Fensterrahmen.Bildschirmrechteck(0, 0, 1920, 1032);

        Assert.Equal(new Thickness(8, 8, 8, 8), Fensterrahmen.Ueberstand(client, arbeitsbereich, 1, 1));
        Assert.Equal(new Thickness(4, 4, 4, 4), Fensterrahmen.Ueberstand(client, arbeitsbereich, 2, 2));
    }

    [Fact]
    public void Ohne_Ueberstand_kein_Rand()
    {
        var bereich = new Fensterrahmen.Bildschirmrechteck(100, 50, 1100, 850);

        Assert.Equal(new Thickness(0), Fensterrahmen.Ueberstand(bereich, new Fensterrahmen.Bildschirmrechteck(0, 0, 1920, 1032), 1, 1));
    }

    [Fact]
    public Task Hauptfenster_hat_eigene_Titelleiste_statt_Windows_Rahmen() => MitHauptfenster((fenster, _) =>
    {
        var chrome = WindowChrome.GetWindowChrome(fenster);

        Assert.NotNull(chrome);
        Assert.Equal(HauptFenster.TitelleistenHoehe, chrome.CaptionHeight);
        Assert.False(chrome.UseAeroCaptionButtons);
        Assert.Equal(NonClientFrameEdges.Left | NonClientFrameEdges.Right | NonClientFrameEdges.Bottom, chrome.NonClientFrameEdges);
        Assert.False(fenster.AllowsTransparency);
        Assert.Equal(["Minimieren", "Maximieren", "Schließen"], Fensterknoepfe(fenster).Select(AutomationProperties.GetName));
    });

    [Fact]
    public Task Maximieren_Knopf_meldet_sich_fuer_das_Snap_Layout() => MitHauptfenster((fenster, _) =>
    {
        var maximieren = (Button)fenster.FindName("MaximierenKnopf");

        Assert.Equal(HtMaxButton, Trefferpruefung(fenster, Mitte(maximieren)));
    });

    [Fact]
    public Task Freie_Titelleiste_zieht_das_Fenster_Tabs_und_Knoepfe_bleiben_bedienbar() => MitHauptfenster((fenster, haupt) =>
    {
        haupt.Streams.Oeffnen(TestKanaele.A);
        Abarbeiten();
        var tab = Nachfahren<ListBoxItem>(fenster).First();
        var minimieren = Fensterknoepfe(fenster).First();
        var freieFlaeche = fenster.PointToScreen(new Point(fenster.ActualWidth / 2, HauptFenster.TitelleistenHoehe / 2));

        Assert.Equal(HtCaption, Trefferpruefung(fenster, freieFlaeche));
        Assert.Equal(HtClient, Trefferpruefung(fenster, Mitte(tab)));
        Assert.Equal(HtClient, Trefferpruefung(fenster, Mitte(minimieren)));
    });

    [Fact]
    public Task Vollbild_hat_keine_Titelleiste_und_kehrt_zum_Rahmen_zurueck() => MitHauptfenster((fenster, haupt) =>
    {
        haupt.Streams.Oeffnen(TestKanaele.A);
        haupt.Streams.IstVollbild = true;
        Abarbeiten();

        Assert.Equal(0, WindowChrome.GetWindowChrome(fenster).CaptionHeight);
        Assert.Equal(NonClientFrameEdges.None, WindowChrome.GetWindowChrome(fenster).NonClientFrameEdges);

        haupt.Streams.IstVollbild = false;
        Abarbeiten();

        Assert.Equal(HauptFenster.TitelleistenHoehe, WindowChrome.GetWindowChrome(fenster).CaptionHeight);
        Assert.Equal(new Thickness(0), ((FrameworkElement)fenster.FindName("Inhalt")).Margin);
    });

    private static IEnumerable<Button> Fensterknoepfe(Window fenster) =>
        Nachfahren<Button>(fenster).Where(knopf => knopf.Style is { } stil && IstFensterknopfStil(stil));

    private static bool IstFensterknopfStil(Style stil) =>
        stil == Application.Current.FindResource("FensterKnopf") || stil.BasedOn is { } basis && IstFensterknopfStil(basis);

    private static IEnumerable<T> Nachfahren<T>(DependencyObject wurzel)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(wurzel); i++)
        {
            var kind = VisualTreeHelper.GetChild(wurzel, i);
            if (kind is T treffer)
                yield return treffer;
            foreach (var tiefer in Nachfahren<T>(kind))
                yield return tiefer;
        }
    }

    private static Point Mitte(FrameworkElement element) => element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));

    /// <summary>Fragt das Fenster wie Windows, was an einem Bildschirmpunkt liegt.</summary>
    private static int Trefferpruefung(Window fenster, Point bildschirm)
    {
        var handle = new WindowInteropHelper(fenster).Handle;
        var x = (int)Math.Round(bildschirm.X) & 0xFFFF;
        var y = (int)Math.Round(bildschirm.Y) & 0xFFFF;
        return (int)SendMessageW(handle, 0x0084, 0, (y << 16) | x);
    }

    private static Task MitHauptfenster(Action<HauptFenster, HauptViewModel> test) => WpfTestThread.AusfuehrenAsync(async () =>
    {
        var (haupt, _) = AnsichtenTests.HauptViewModelBauen();
        var fenster = new HauptFenster(haupt) { Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            fenster.Show();
            Abarbeiten();
            test(fenster, haupt);
        }
        finally
        {
            fenster.Close();
            await haupt.BeendenAsync(null);
        }
    });

    private static void Abarbeiten() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint hwnd, int nachricht, nint wParam, nint lParam);
}
