using System.Windows;
using Cavea.App.Infrastruktur;

namespace Cavea.App.Anmeldung;

/// <summary>Einrichtungsdialog für die Twitch-Client-ID.</summary>
public partial class EinrichtungFenster : Window
{
    public EinrichtungFenster(EinrichtungViewModel viewModel)
    {
        InitializeComponent();
        DialogVerbindung.Verbinden(this, viewModel);
    }
}
