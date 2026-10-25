using System.Windows;
using Cavea.App.Infrastruktur;

namespace Cavea.App.Anmeldung;

/// <summary>Einrichtungsdialog für die Twitch-Client-ID.</summary>
public partial class EinrichtungFenster : Window
{
    /// <summary>Erzeugt das Fenster.</summary>
    public EinrichtungFenster(EinrichtungViewModel viewModel)
    {
        InitializeComponent();
        DialogVerbindung.Verbinden(this, viewModel);
    }
}
