using System.Windows;
using Cavea.App.Infrastruktur;

namespace Cavea.App.Anmeldung;

/// <summary>Anmeldedialog mit Device-Code; fordert beim Öffnen einen Code an.</summary>
public partial class AnmeldungFenster : Window
{
    private readonly AnmeldungViewModel _viewModel;

    /// <summary>Erzeugt das Fenster.</summary>
    public AnmeldungFenster(AnmeldungViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DialogVerbindung.Verbinden(this, viewModel);
        Loaded += BeiGeladen;
    }

    private async void BeiGeladen(object sender, RoutedEventArgs e)
    {
        Loaded -= BeiGeladen;
        await _viewModel.StartenAsync();
    }
}
