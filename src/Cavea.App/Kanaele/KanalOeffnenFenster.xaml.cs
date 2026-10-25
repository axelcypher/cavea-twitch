using System.Windows;
using Cavea.App.Infrastruktur;

namespace Cavea.App.Kanaele;

/// <summary>Dialog „Kanal öffnen“.</summary>
public partial class KanalOeffnenFenster : Window
{
    /// <summary>Erzeugt das Fenster.</summary>
    public KanalOeffnenFenster(KanalOeffnenViewModel viewModel)
    {
        InitializeComponent();
        DialogVerbindung.Verbinden(this, viewModel);
    }
}
