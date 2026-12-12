using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Cavea.App.Gemeinsam;
using Cavea.App.Streams;
using Cavea.Core.Einstellungen;

namespace Cavea.App.Hauptfenster;

/// <summary>
/// Hauptfenster ohne Windows-Titelleiste: Die Tab-Leiste ist die Titelleiste (siehe <see cref="Fensterrahmen"/>).
/// Ansichtslogik: Fensterknöpfe, Vollbild (randloses, maximiertes Fenster), Fensterlage, Strg+L und die Taste M
/// außerhalb von Textfeldern.
/// </summary>
public partial class HauptFenster : Window
{
    /// <summary>Strg+L: Chat-Eingabe fokussieren.</summary>
    public static readonly RoutedCommand ChatEingabeFokussieren = new(nameof(ChatEingabeFokussieren), typeof(HauptFenster));

    /// <summary>Kanalliste verwalten, etwa aus dem Leerzustand des Stream-Bereichs.</summary>
    public static readonly RoutedCommand KanallisteVerwalten = new(nameof(KanallisteVerwalten), typeof(HauptFenster));

    /// <summary>Fensterknopf Maximieren bzw. Wiederherstellen.</summary>
    public static readonly RoutedCommand MaximierenUmschalten = new(nameof(MaximierenUmschalten), typeof(HauptFenster));

    /// <summary>Höhe der eigenen Titelleiste (Stream-Tab-Leiste) in geräteunabhängigen Pixeln.</summary>
    public const double TitelleistenHoehe = 36;

    private readonly HauptViewModel _viewModel;
    private readonly Fensterrahmen _rahmen;
    private WindowState _zustandVorVollbild;
    private WindowStyle _stilVorVollbild;
    private ResizeMode _groessenmodusVorVollbild;
    private Rect _lageVorVollbild;
    private bool _imVollbild;

    /// <summary>Erzeugt das Fenster.</summary>
    public HauptFenster(HauptViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;

        _rahmen = new Fensterrahmen(this, Inhalt, MaximierenKnopf, TitelleistenHoehe);
        CommandBindings.Add(new CommandBinding(ChatEingabeFokussieren, (_, _) => ChatEingabeAnzeigen()));
        CommandBindings.Add(new CommandBinding(KanallisteVerwalten, (_, _) => _viewModel.KanallisteVerwaltenCommand.Execute(null)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) => SystemCommands.MinimizeWindow(this)));
        CommandBindings.Add(new CommandBinding(MaximierenUmschalten, (_, _) => Fensterrahmen.MaximierenUmschalten(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => SystemCommands.CloseWindow(this)));
        _viewModel.Streams.PropertyChanged += BeiStreamsGeaendert;
        Closed += (_, _) => _viewModel.Streams.PropertyChanged -= BeiStreamsGeaendert;
        FensterlageAnwenden(viewModel.GespeicherteFensterlage);

        // Laufend speichern (verzögert im ViewModel), damit die Lage auch ein hartes Ende übersteht.
        LocationChanged += (_, _) => FensterlageMelden();
        SizeChanged += (_, _) => FensterlageMelden();
        StateChanged += (_, _) => FensterlageMelden();
    }

    /// <summary>Aktuelle Lage für die Einstellungen; im Vollbild die Lage davor.</summary>
    public Fensterlage FensterlageErmitteln()
    {
        var maximiert = _imVollbild ? _zustandVorVollbild == WindowState.Maximized : WindowState == WindowState.Maximized;
        var lage = _imVollbild ? _lageVorVollbild : WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        return new Fensterlage(lage.Left, lage.Top, lage.Width, lage.Height, maximiert);
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.M || Keyboard.Modifiers != ModifierKeys.None || IstTexteingabe(Keyboard.FocusedElement))
            return;

        _viewModel.Streams.StummUmschaltenCommand.Execute(null);
        e.Handled = true;
    }

    private void FensterlageMelden()
    {
        if (IsLoaded)
            _viewModel.FensterlageGeaendert(FensterlageErmitteln());
    }

    /// <summary>Strg+L: blendet den Chat bei Bedarf ein und fokussiert seine Eingabe, sobald sie sichtbar ist.</summary>
    private void ChatEingabeAnzeigen()
    {
        if (_viewModel.Chat.IstSichtbar)
        {
            ChatAnsicht.EingabeFokussieren();
            return;
        }

        _viewModel.Chat.IstSichtbar = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => ChatAnsicht.EingabeFokussieren());
    }

    private static bool IstTexteingabe(IInputElement? element) =>
        element is TextBoxBase or PasswordBox || (element is ComboBox { IsEditable: true });

    private void BeiStreamsGeaendert(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StreamBereichViewModel.IstVollbild))
            VollbildAnwenden(_viewModel.Streams.IstVollbild);
    }

    private void VollbildAnwenden(bool vollbild)
    {
        if (vollbild == _imVollbild)
            return;

        if (vollbild)
        {
            _zustandVorVollbild = WindowState;
            _stilVorVollbild = WindowStyle;
            _groessenmodusVorVollbild = ResizeMode;
            _lageVorVollbild = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            _imVollbild = true;

            // Erst normal, dann randlos maximiert: so deckt das Fenster auch die Taskleiste ab.
            WindowState = WindowState.Normal;
            _rahmen.Vollbild(true);
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            _imVollbild = false;
            _rahmen.Vollbild(false);
            WindowStyle = _stilVorVollbild;
            ResizeMode = _groessenmodusVorVollbild;
            WindowState = _zustandVorVollbild;
        }
    }

    private void FensterlageAnwenden(Fensterlage? gespeichert)
    {
        var bildschirm = new Rect(
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight);
        if (FensterlagePruefer.Anpassen(gespeichert, bildschirm) is not { } lage)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = lage.Links;
        Top = lage.Oben;
        Width = lage.Breite;
        Height = lage.Hoehe;
        if (lage.Maximiert)
            WindowState = WindowState.Maximized;
    }
}
