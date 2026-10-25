using System.ComponentModel;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace Cavea.App.Web;

/// <summary>
/// Kanalpunkte-Popout: das offizielle Twitch-Chat-Popout im gemeinsamen WebView2-Profil (ADR 0002).
/// Ansichtslogik: WebView2 starten, bei Kanalwechsel neu navigieren, fremde Links extern öffnen.
/// </summary>
public partial class KanalpunkteFenster : Window
{
    private readonly KanalpunkteViewModel _viewModel;
    private bool _bereit;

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
        try
        {
            await Browser.EnsureCoreWebView2Async(await _viewModel.UmgebungAsync());
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            _viewModel.Fehler = $"Das Kanalpunkte-Popout ließ sich nicht öffnen: {ex.Message}";
            return;
        }

        if (!IsLoaded)
            return;

        Browser.CoreWebView2.NavigationStarting += BeiNavigation;
        Browser.CoreWebView2.NewWindowRequested += BeiNeuemFenster;
        _bereit = true;
        Navigieren();
    }

    private void BeiViewModelGeaendert(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(KanalpunkteViewModel.Adresse))
            Navigieren();
    }

    private void Navigieren()
    {
        if (_bereit && _viewModel.Adresse is { } adresse)
            Browser.CoreWebView2.Navigate(adresse.AbsoluteUri);
    }

    private void BeiNavigation(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var ziel) && !TwitchAdressen.IstTwitch(ziel))
        {
            e.Cancel = true;
            _viewModel.ExternOeffnen(ziel);
        }
    }

    private void BeiNeuemFenster(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var ziel))
            _viewModel.ExternOeffnen(ziel);
    }

    private void BeiGeschlossen(object? sender, EventArgs e)
    {
        Closed -= BeiGeschlossen;
        _viewModel.PropertyChanged -= BeiViewModelGeaendert;
        if (Browser.CoreWebView2 is { } kern)
        {
            kern.NavigationStarting -= BeiNavigation;
            kern.NewWindowRequested -= BeiNeuemFenster;
        }

        Browser.Dispose();
    }
}
