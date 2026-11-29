using System.Windows;
using Cavea.App.Infrastruktur;

namespace Cavea.App.Konfiguration;

/// <summary>Dialog „Wert speichern“ mit maskierter Eingabe.</summary>
public partial class WertEingabeFenster : Window
{
    /// <summary>Erzeugt das Fenster.</summary>
    public WertEingabeFenster(WertEingabeViewModel viewModel)
    {
        InitializeComponent();
        DialogVerbindung.Verbinden(this, viewModel);
        Closed += (_, _) =>
        {
            // Erst abmelden, dann leeren: Sonst schriebe das Leeren über PasswordChanged einen leeren Wert ins ViewModel.
            WertFeld.PasswordChanged -= BeiWertGeaendert;
            WertFeld.Clear();
        };
    }

    // PasswordBox.Password lässt sich bewusst nicht binden; der Wert geht nur in das ViewModel, nie in ein Log.
    private void BeiWertGeaendert(object sender, RoutedEventArgs e)
    {
        if (DataContext is WertEingabeViewModel viewModel)
            viewModel.Wert = WertFeld.Password;
    }
}
