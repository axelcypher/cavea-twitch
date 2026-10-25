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
}
