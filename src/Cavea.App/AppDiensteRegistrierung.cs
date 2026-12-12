using System.Net.Http.Headers;
using System.Windows.Threading;
using Cavea.App.Anmeldung;
using Cavea.App.Bilder;
using Cavea.App.Chat;
using Cavea.App.Fluestern;
using Cavea.App.Hauptfenster;
using Cavea.App.Infrastruktur;
using Cavea.App.Kanaele;
using Cavea.App.Start;
using Cavea.App.Streams;
using Cavea.App.Tracking;
using Cavea.App.Updates;
using Cavea.App.Web;
using Cavea.App.Yamtrack;
using Cavea.Core;
using Cavea.Core.Ablage;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Twitch;
using Cavea.Core.Updates;
using Cavea.Core.Yamtrack;
using Cavea.Wiedergabe;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Cavea.App;

/// <summary>Registriert die Oberfläche samt Kern, Twitch und Wiedergabe.</summary>
public static class AppDiensteRegistrierung
{
    private static readonly string Version = typeof(AppDiensteRegistrierung).Assembly.GetName().Version?.ToString(3) ?? "0";

    /// <param name="dienste">Dienstsammlung des Hosts.</param>
    /// <param name="pfade">Ablageorte der App.</param>
    /// <param name="dispatcher">Dispatcher des UI-Threads.</param>
    public static IServiceCollection AddCaveaApp(this IServiceCollection dienste, CaveaPfade pfade, Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(pfade);
        ArgumentNullException.ThrowIfNull(dispatcher);

        // Grundlagen, die Kern, Twitch und Wiedergabe erwarten
        dienste.AddSingleton(pfade);
        dienste.TryAddSingleton(TimeProvider.System);
        dienste.AddSingleton<IUiThread>(new WpfUiThread(dispatcher));
        dienste.AddSingleton<IZugangsSpeicher>(sp =>
            new DpapiZugangsSpeicher(pfade.ZugangsDatei, sp.GetRequiredService<ILogger<DpapiZugangsSpeicher>>()));
        // Twitch-Client-ID, Yamtrack-Adresse und -Token dürfen im Windows-Tresor stehen (Standardpfade der Latinum-Apps,
        // Castellan füllt sie aus Vault); gelesen werden sie, sobald die Einstellungen geladen sind.
        dienste.TryAddSingleton<IAnmeldedaten, WindowsAnmeldedaten>();
        dienste.TryAddSingleton<IAnmeldedatenSchreiber, WindowsAnmeldedaten>();
        dienste.TryAddSingleton<IWindowsStart, RegistryWindowsStart>();
        dienste.AddSingleton(sp =>
            new ZugangsvorgabenQuelle(sp.GetRequiredService<IAnmeldedaten>(), sp.GetRequiredService<ILogger<ZugangsvorgabenQuelle>>()));
        dienste.AddSingleton(sp =>
            new DpapiYamtrackTokenSpeicher(pfade.YamtrackTokenDatei, sp.GetRequiredService<ILogger<DpapiYamtrackTokenSpeicher>>()));
        dienste.AddSingleton<IYamtrackTokenSpeicher>(sp =>
            new YamtrackTokenMitVorgabe(sp.GetRequiredService<ZugangsvorgabenQuelle>(), sp.GetRequiredService<DpapiYamtrackTokenSpeicher>()));
        dienste.AddHttpClient(BildCache.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Cavea", Version));
        });

        dienste.AddCaveaKern();
        dienste.AddCaveaTwitch();
        dienste.AddCaveaWiedergabe();
        dienste.AddCaveaYamtrack();
        // Updates: Prüfen und Laden im Kern, Dialog und msiexec unter Windows
        dienste.TryAddSingleton<IUpdateSystem, WindowsUpdateSystem>();
        dienste.AddCaveaUpdates(AppVersion.Text);

        // Infrastruktur der Oberfläche
        dienste.AddSingleton<IDialogDienst, DialogDienst>();
        dienste.AddSingleton<IBrowserStarter, SystemBrowser>();
        dienste.AddSingleton<IZwischenablage, WpfZwischenablage>();
        dienste.AddSingleton<AnimationsTakt>();
        dienste.AddSingleton<BildCache>();
        dienste.AddSingleton<IBildCache>(sp => sp.GetRequiredService<BildCache>());
        dienste.AddSingleton<IMpvFensterFabrik, MpvHostFabrik>();
        dienste.AddSingleton<SessionVorrang>();
        dienste.AddSingleton<ChatDarstellung>();
        dienste.AddSingleton<ChatZeilenFabrik>();

        // Hauptfenster und seine Teile leben so lange wie die App
        dienste.AddSingleton<StreamBereichViewModel>();
        dienste.AddSingleton<IKanalOeffner>(sp => sp.GetRequiredService<StreamBereichViewModel>());
        dienste.AddSingleton<ChatBereichViewModel>();
        dienste.AddSingleton<SeitenleisteViewModel>();
        dienste.AddSingleton<TrackingKoordinator>();
        dienste.AddSingleton<YamtrackKoordinator>();
        dienste.AddSingleton<AutostartKoordinator>();
        dienste.AddSingleton<FluesternViewModel>();
        dienste.AddSingleton<WebAnmeldungsStatus>();
        dienste.AddSingleton<UpdateHinweisViewModel>();
        dienste.AddSingleton<AnmeldungsKoordinator>();
        dienste.AddSingleton<IApiAnmeldung>(sp => sp.GetRequiredService<AnmeldungsKoordinator>());
        dienste.AddSingleton<HauptViewModel>();
        dienste.AddSingleton<HauptFenster>();
        dienste.AddSingleton<StartAblauf>();
        dienste.AddSingleton<KanalStarter>();

        // ViewModels der Dialoge erzeugt der DialogDienst bei jedem Öffnen neu (ActivatorUtilities),
        // damit der Container sie nicht bis zum Beenden festhält; freigegeben werden sie mit ihrem Fenster.
        return dienste;
    }
}
