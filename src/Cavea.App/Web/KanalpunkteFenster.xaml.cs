using System.ComponentModel;
using System.Windows;

namespace Cavea.App.Web;

/// <summary>
/// Kanalpunkte-Popout: das offizielle Twitch-Chat-Popout im gemeinsamen WebView2-Profil (ADR 0002).
/// Ansichtslogik: WebView2 starten, bei Kanalwechsel neu navigieren, fremde Links extern öffnen.
/// </summary>
public partial class KanalpunkteFenster : Window
{
    private readonly KanalpunkteViewModel _viewModel;
    private IDisposable? _schutz;

    /// <summary>Erzeugt das Fenster.</summary>
    public KanalpunkteFenster(KanalpunkteViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
        _viewModel.PropertyChanged += BeiViewModelGeaendert;
        Loaded += BeiGeladen;
        Closed += BeiGeschlossen;
    }

    private async void BeiGeladen(object sender, RoutedEventArgs e)
    {
        Loaded -= BeiGeladen;
        if (await TwitchNavigationsschutz.StartenAsync(Browser, _viewModel.UmgebungAsync, "Das Kanalpunkte-Popout ließ sich nicht öffnen") is { } fehler)
        {
            _viewModel.Fehler = fehler;
            return;
        }

        if (!IsLoaded)
            return;

        _schutz = TwitchNavigationsschutz.Anbinden(Browser.CoreWebView2, _viewModel.ExternOeffnen);
        Navigieren();
    }

    private void BeiViewModelGeaendert(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(KanalpunkteViewModel.Adresse))
            Navigieren();
    }

    private void Navigieren()
    {
        if (_schutz is not null && _viewModel.Adresse is { } adresse)
            Browser.CoreWebView2.Navigate(adresse.AbsoluteUri);
    }

    private void BeiGeschlossen(object? sender, EventArgs e)
    {
        Closed -= BeiGeschlossen;
        _viewModel.PropertyChanged -= BeiViewModelGeaendert;
        _schutz?.Dispose();
        _schutz = null;
        Browser.Dispose();
    }
}
