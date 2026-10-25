using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Cavea.App.Hauptfenster;
using Cavea.App.Tests.Hilfen;

namespace Cavea.App.Tests.Ansichten;

/// <summary>Tastenkürzel des Hauptfensters: M (Ton), Esc (Vollbild beenden) und Strg+W (Tab schließen).</summary>
/// <remarks>
/// M und Esc laufen als echte Tastenereignisse durch das Fenster. Strg+W prüft die Tastenbelegung selbst, weil
/// WPF Modifikatoren vom echten Tastaturzustand liest, den ein Test nicht vortäuschen kann.
/// </remarks>
[Collection(WpfSammlung.Name)]
public sealed class TastenkuerzelTests
{
    [Fact]
    public Task M_schaltet_den_Ton_des_Vordergrunds_um() => MitHauptfenster((fenster, haupt) =>
    {
        haupt.Streams.Oeffnen(TestKanaele.A);
        var stream = haupt.Streams.Tabs[0].Streams[0];
        Keyboard.ClearFocus();

        Taste(fenster, Key.M);
        Assert.True(stream.IstStumm);

        Taste(fenster, Key.M);
        Assert.False(stream.IstStumm);
    });

    [Fact]
    public Task Esc_beendet_das_Vollbild() => MitHauptfenster((fenster, haupt) =>
    {
        haupt.Streams.Oeffnen(TestKanaele.A);
        haupt.Streams.IstVollbild = true;
        Abarbeiten();
        Assert.Equal(WindowStyle.None, fenster.WindowStyle);

        Taste(fenster, Key.Escape);

        Assert.False(haupt.Streams.IstVollbild);
        Assert.NotEqual(WindowStyle.None, fenster.WindowStyle);
    });

    [Fact]
    public Task Strg_W_schliesst_den_aktiven_Stream_Tab() => MitHauptfenster((fenster, haupt) =>
    {
        haupt.Streams.Oeffnen(TestKanaele.A);
        haupt.Streams.Oeffnen(TestKanaele.B);

        var bindung = fenster.InputBindings.OfType<KeyBinding>().Single(b => b.Key == Key.W && b.Modifiers == ModifierKeys.Control);
        Assert.True(bindung.Command.CanExecute(bindung.CommandParameter));
        bindung.Command.Execute(bindung.CommandParameter);

        Assert.Equal(TestKanaele.A, Assert.Single(haupt.Streams.Tabs).Streams[0].Kanal);
        Assert.Same(haupt.Streams.Tabs[0], haupt.Streams.AktiverTab);
    });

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

    /// <summary>Schickt ein Tastenereignis ohne Modifikatoren durch das Fenster, wie es die Tastatur täte.</summary>
    private static void Taste(Window fenster, Key taste)
    {
        var quelle = PresentationSource.FromVisual(fenster)!;
        fenster.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, quelle, 0, taste) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        fenster.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, quelle, 0, taste) { RoutedEvent = Keyboard.KeyDownEvent });
        Abarbeiten();
    }

    private static void Abarbeiten() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
}
