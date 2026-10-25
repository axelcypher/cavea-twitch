using System.Windows;

namespace Cavea.App.Fluestern;

/// <summary>Flüsterfenster. Ansichtslogik: meldet dem ViewModel, ob das Fenster aktiv ist (für „gelesen“).</summary>
public partial class FluesternFenster : Window
{
    private readonly FluesternViewModel _viewModel;

    /// <summary>Erzeugt das Fenster.</summary>
    public FluesternFenster(FluesternViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
        Activated += BeiAktiviert;
        Deactivated += BeiDeaktiviert;
        Closed += BeiGeschlossen;
    }

    private void BeiAktiviert(object? sender, EventArgs e)
    {
        _viewModel.IstFensterAktiv = true;
        Eingabe.Focus();
    }

    private void BeiDeaktiviert(object? sender, EventArgs e) => _viewModel.IstFensterAktiv = false;

    private void BeiGeschlossen(object? sender, EventArgs e)
    {
        Activated -= BeiAktiviert;
        Deactivated -= BeiDeaktiviert;
        Closed -= BeiGeschlossen;
        _viewModel.IstFensterAktiv = false;
    }
}
