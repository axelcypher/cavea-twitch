using System.Windows;
using System.Windows.Threading;
using Cavea.App.Infrastruktur;
using Cavea.Wiedergabe.Schattenplayer;
using Microsoft.Web.WebView2.Core;

namespace Cavea.App.Web;

/// <summary>
/// Web-Anmeldung bei twitch.tv im gemeinsamen WebView2-Profil. Ansichtslogik: WebView2 mit der Profil-Umgebung
/// starten, Navigationen außerhalb von twitch.tv in den Standardbrowser umleiten und den Login über die Cookies des
/// eigenen WebView2 regelmäßig prüfen.
/// </summary>
public partial class WebAnmeldungFenster : Window
{
    private static readonly TimeSpan PruefAbstand = TimeSpan.FromSeconds(2);

    private readonly WebAnmeldungViewModel _viewModel;
    private readonly DispatcherTimer _pruefTakt;
    private IDisposable? _schutz;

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
        if (await TwitchNavigationsschutz.StartenAsync(Browser, _viewModel.UmgebungAsync, "Die Anmeldeseite ließ sich nicht öffnen") is { } fehler)
        {
            _viewModel.LadefehlerMelden(fehler);
            return;
        }

        if (!IsLoaded)
            return;

        _schutz = TwitchNavigationsschutz.Anbinden(Browser.CoreWebView2, _viewModel.ExternOeffnen);
        Browser.CoreWebView2.NavigationCompleted += BeiNavigationAbgeschlossen;
        Browser.CoreWebView2.Navigate(WebAnmeldungViewModel.Adresse.AbsoluteUri);
        _pruefTakt.Start();
    }

    private async void BeiNavigationAbgeschlossen(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
            _viewModel.LadefehlerMelden($"Die Seite ließ sich nicht laden ({e.WebErrorStatus}). Prüfe die Internetverbindung.");
        await Pruefen();
    }

    private async void BeiPruefTakt(object? sender, EventArgs e) => await Pruefen();

    // Eigene Cookies statt eines weiteren, unsichtbaren WebView2 je Prüfung.
    private Task Pruefen() =>
        Browser.CoreWebView2 is { } kern
            ? _viewModel.PruefenAsync(() => WebLoginCookie.PruefenAsync(kern.CookieManager))
            : Task.CompletedTask;

    private void BeiGeschlossen(object? sender, EventArgs e)
    {
        Closed -= BeiGeschlossen;
        _pruefTakt.Stop();
        _pruefTakt.Tick -= BeiPruefTakt;
        _schutz?.Dispose();
        if (Browser.CoreWebView2 is { } kern)
            kern.NavigationCompleted -= BeiNavigationAbgeschlossen;

        Browser.Dispose();
    }
}
