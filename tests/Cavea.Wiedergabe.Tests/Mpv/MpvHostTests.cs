using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Cavea.Wiedergabe.Mpv;
using Cavea.Wiedergabe.Tests.Hilfen;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Mpv;

/// <summary>Echtes WPF-Fenster außerhalb des Bildschirms, ohne libmpv.</summary>
public sealed partial class MpvHostTests
{
    private const int WmLButtonDown = 0x0201;
    private const int WmLButtonDblClk = 0x0203;
    private static readonly TimeSpan Frist = TimeSpan.FromSeconds(30);

    [Fact]
    public void Handle_entsteht_einmal_und_uebersteht_das_Umhaengen()
    {
        StaThread.Ausfuehren(
            async () =>
            {
                var host = new MpvHost();
                var erzeugt = 0;
                host.HandleErzeugt += (_, _) => erzeugt++;
                var (fenster, links, rechts) = Fensteraufbau();
                links.Child = host;
                fenster.Show();
                await StaThread.DispatcherLeerenAsync();

                var handle = host.Fensterhandle;
                Assert.NotEqual(0, handle);
                Assert.Equal(1, erzeugt);
                Assert.Equal(handle, ((IMpvFenster)host).Fensterhandle);

                // Wie beim Wechsel zwischen Stream-Tab und Kachel: aus dem Baum nehmen und anderswo einhängen.
                links.Child = null;
                await StaThread.DispatcherLeerenAsync();
                rechts.Child = host;
                await StaThread.DispatcherLeerenAsync();

                Assert.Equal(handle, host.Fensterhandle);
                Assert.True(IsWindow(handle));
                Assert.Equal(1, erzeugt);

                fenster.Close();
                host.Dispose();
                Assert.Equal(0, host.Fensterhandle);
                Assert.False(IsWindow(handle));
            },
            Frist);
    }

    [Fact]
    public void Klicks_auf_die_schwarze_Flaeche_und_aus_mpv_kommen_auf_dem_UI_Thread()
    {
        StaThread.Ausfuehren(
            async () =>
            {
                var host = new MpvHost();
                var uiThread = Environment.CurrentManagedThreadId;
                var klicks = new List<int>();
                var doppelklicks = new List<int>();
                host.Klick += (_, _) => klicks.Add(Environment.CurrentManagedThreadId);
                host.Doppelklick += (_, _) => doppelklicks.Add(Environment.CurrentManagedThreadId);
                var (fenster, links, _) = Fensteraufbau();
                links.Child = host;
                fenster.Show();
                await StaThread.DispatcherLeerenAsync();

                SendMessageW(host.Fensterhandle, WmLButtonDown, 1, 0);
                SendMessageW(host.Fensterhandle, WmLButtonDblClk, 1, 0);
                await Task.Run(() =>
                {
                    ((IMpvKlickZiel)host).KlickMelden();
                    ((IMpvKlickZiel)host).DoppelklickMelden();
                });
                await StaThread.DispatcherLeerenAsync();

                Assert.Equal([uiThread, uiThread], klicks);
                Assert.Equal([uiThread, uiThread], doppelklicks);
                fenster.Close();
                host.Dispose();
            },
            Frist);
    }

    private static (Window Fenster, Border Links, Border Rechts) Fensteraufbau()
    {
        var links = new Border { Width = 160, Height = 90 };
        var rechts = new Border { Width = 160, Height = 90 };
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(links);
        panel.Children.Add(rechts);
        var fenster = new Window
        {
            Content = panel,
            Width = 400,
            Height = 200,
            Left = -10000,
            Top = -10000,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStyle = WindowStyle.None,
        };
        return (fenster, links, rechts);
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint fenster);

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint fenster, int nachricht, nint wParam, nint lParam);
}
