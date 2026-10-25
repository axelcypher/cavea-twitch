using System.Windows;
using System.Windows.Threading;
using Cavea.App.Infrastruktur;
using Microsoft.Web.WebView2.Core;

namespace Cavea.App.Web;

/// <summary>
/// Web-Anmeldung bei twitch.tv im gemeinsamen WebView2-Profil. Ansichtslogik: WebView2 mit der Profil-Umgebung
/// starten, Navigationen außerhalb von twitch.tv in den Standardbrowser umleiten und den Login regelmäßig prüfen.
/// </summary>
public partial class WebAnmeldungFenster : Window
{
    private static readonly TimeSpan PruefAbstand = TimeSpan.FromSeconds(2);

    private readonly WebAnmeldungViewModel _viewModel;
    private readonly DispatcherTimer _pruefTakt;

    /// <summary>Erzeugt das Fenster.</summary>
    public WebAnmeldungFenster(WebAnmeldungViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DialogVerbindung.Verbinden(this, viewModel);

        // Twitch setzt das Login-Cookie teils ohne Navigation; deshalb zusätzlich in festen Abständen prüfen.
        _pruefTakt = new DispatcherTimer(DispatcherPriority.Background) { Interval = PruefAbstand };
        _pruefTakt.Tick += BeiPruefTakt;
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
            _viewModel.LadefehlerMelden($"Die Anmeldeseite ließ sich nicht öffnen: {ex.Message}");
            return;
        }

        if (!IsLoaded)
            return;

        Browser.CoreWebView2.NavigationStarting += BeiNavigation;
        Browser.CoreWebView2.NewWindowRequested += BeiNeuemFenster;
        Browser.CoreWebView2.NavigationCompleted += BeiNavigationAbgeschlossen;
        Browser.CoreWebView2.Navigate(_viewModel.Adresse.AbsoluteUri);
        _pruefTakt.Start();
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

    private async void BeiNavigationAbgeschlossen(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
            _viewModel.LadefehlerMelden($"Die Seite ließ sich nicht laden ({e.WebErrorStatus}). Prüfe die Internetverbindung.");
        await _viewModel.PruefenAsync();
    }

    private async void BeiPruefTakt(object? sender, EventArgs e) => await _viewModel.PruefenAsync();

    private void BeiGeschlossen(object? sender, EventArgs e)
    {
        Closed -= BeiGeschlossen;
        _pruefTakt.Stop();
        _pruefTakt.Tick -= BeiPruefTakt;
        if (Browser.CoreWebView2 is { } kern)
        {
            kern.NavigationStarting -= BeiNavigation;
            kern.NewWindowRequested -= BeiNeuemFenster;
            kern.NavigationCompleted -= BeiNavigationAbgeschlossen;
        }

        Browser.Dispose();
    }
}
