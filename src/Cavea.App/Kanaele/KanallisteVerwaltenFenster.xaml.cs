using System.Windows;
using Cavea.App.Infrastruktur;

namespace Cavea.App.Kanaele;

/// <summary>Dialog „Kanalliste verwalten“; Umsortieren per Drag &amp; Drop übernimmt <see cref="Gemeinsam.ZiehenVerhalten"/>.</summary>
public partial class KanallisteVerwaltenFenster : Window
{
    /// <summary>Erzeugt das Fenster.</summary>
    public KanallisteVerwaltenFenster(KanallisteVerwaltenViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        DialogVerbindung.Verbinden(this, viewModel);
        viewModel.Starten();
    }
}