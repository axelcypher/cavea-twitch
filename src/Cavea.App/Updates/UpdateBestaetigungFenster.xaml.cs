using System.Windows;
using Cavea.App.Infrastruktur;

namespace Cavea.App.Updates;

/// <summary>Rückfrage vor einem Update.</summary>
public partial class UpdateBestaetigungFenster : Window
{
    /// <summary>Erzeugt das Fenster.</summary>
    public UpdateBestaetigungFenster(UpdateBestaetigungViewModel viewModel)
    {
        InitializeComponent();
        DialogVerbindung.Verbinden(this, viewModel);
    }
}
