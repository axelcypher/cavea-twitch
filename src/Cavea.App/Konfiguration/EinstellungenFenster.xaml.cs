using System.Windows;
using Cavea.App.Infrastruktur;

namespace Cavea.App.Konfiguration;

/// <summary>Einstellungsfenster.</summary>
public partial class EinstellungenFenster : Window
{
    /// <summary>Erzeugt das Fenster.</summary>
    public EinstellungenFenster(EinstellungenViewModel viewModel)
    {
        InitializeComponent();
        DialogVerbindung.Verbinden(this, viewModel);
    }

    // PasswordBox.Password lässt sich bewusst nicht binden; das Token geht nur in das ViewModel, nie in ein Log.
    private void BeiYamtrackTokenGeaendert(object sender, RoutedEventArgs e)
    {
        if (DataContext is EinstellungenViewModel viewModel)
            viewModel.YamtrackToken = YamtrackTokenFeld.Password;
    }
}
