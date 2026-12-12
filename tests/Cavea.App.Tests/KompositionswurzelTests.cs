using System.Windows.Threading;
using Cavea.App.Anmeldung;
using Cavea.App.Hauptfenster;
using Cavea.App.Infrastruktur;
using Cavea.App.Kanaele;
using Cavea.App.Konfiguration;
using Cavea.App.Start;
using Cavea.App.Streams;
using Cavea.App.Tests.Hilfen;
using Cavea.App.Updates;
using Cavea.App.Web;
using Cavea.Core.Ablage;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Chat;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Core.Tracking;
using Cavea.Core.Twitch;
using Cavea.Core.Updates;
using Cavea.Core.Yamtrack;
using Cavea.Wiedergabe.Schattenplayer;
using Cavea.Wiedergabe.Stream;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Cavea.App.Tests;

/// <summary>
/// Prüft die Registrierungen der Oberfläche. Die meisten Tests setzen Fälschungen an die Stelle von Kern, Twitch und
/// Wiedergabe; <see cref="Echte_Registrierungen_von_Kern_Twitch_und_Wiedergabe_sind_vollstaendig"/> prüft den ganzen
/// echten Graphen.
/// </summary>
[Collection(WpfSammlung.Name)]
public sealed class KompositionswurzelTests
{
    [Fact]
    public Task Alle_Dienste_der_Oberflaeche_lassen_sich_aufloesen() => WpfTestThread.AusfuehrenAsync(async () =>
    {
        // Wie in der App asynchron freigeben: einige ViewModels sind nur IAsyncDisposable.
        await using var dienste = Bauen(Dispatcher.CurrentDispatcher);

        Assert.NotNull(dienste.GetRequiredService<StartAblauf>());
        Assert.IsType<DpapiZugangsSpeicher>(dienste.GetRequiredService<IZugangsSpeicher>());
        Assert.IsType<YamtrackTokenMitVorgabe>(dienste.GetRequiredService<IYamtrackTokenSpeicher>());
        var hauptfenster = dienste.GetRequiredService<HauptFenster>();
        Assert.Same(dienste.GetRequiredService<HauptViewModel>(), hauptfenster.DataContext);
        hauptfenster.Close();
        Assert.Same(dienste.GetRequiredService<HauptViewModel>().Streams, dienste.GetRequiredService<IKanalOeffner>());
        Assert.Same(TimeProvider.System, dienste.GetRequiredService<TimeProvider>());
        Assert.Same(dienste.GetRequiredService<AnmeldungsKoordinator>(), dienste.GetRequiredService<IApiAnmeldung>());
    });

    [Fact]
    public Task Eine_vorher_registrierte_Zeitquelle_bleibt_erhalten() => WpfTestThread.AusfuehrenAsync(async () =>
    {
        var zeit = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        await using var dienste = Bauen(Dispatcher.CurrentDispatcher, sammlung => sammlung.AddSingleton<TimeProvider>(zeit));

        Assert.Same(zeit, dienste.GetRequiredService<TimeProvider>());
    });

    [Fact]
    public Task Dialog_ViewModels_entstehen_frisch_aus_dem_Container() => WpfTestThread.AusfuehrenAsync(async () =>
    {
        await using var dienste = Bauen(Dispatcher.CurrentDispatcher);

        foreach (var typ in new[]
                 {
                     typeof(EinrichtungViewModel), typeof(AnmeldungViewModel), typeof(WebAnmeldungViewModel), typeof(KanalOeffnenViewModel),
                     typeof(KanallisteVerwaltenViewModel), typeof(EinstellungenViewModel), typeof(KanalpunkteViewModel),
                 })
        {
            var erstes = ActivatorUtilities.CreateInstance(dienste, typ);
            var zweites = ActivatorUtilities.CreateInstance(dienste, typ);
            Assert.NotSame(erstes, zweites);
            (erstes as IDisposable)?.Dispose();
            (zweites as IDisposable)?.Dispose();
        }
    });

    [Fact]
    public Task Echte_Registrierungen_von_Kern_Twitch_und_Wiedergabe_sind_vollstaendig() => WpfTestThread.AusfuehrenAsync(async () =>
    {
        var sammlung = new ServiceCollection();
        sammlung.AddLogging();
        var ordner = Path.Combine(Path.GetTempPath(), "cavea-tests", Guid.NewGuid().ToString("N"));
        sammlung.AddCaveaApp(new CaveaPfade(ordner, ordner), Dispatcher.CurrentDispatcher);

        // ValidateOnBuild prüft den ganzen Graphen, ohne Verbindungen aufzubauen.
        await using var dienste = sammlung.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.IsType<DpapiZugangsSpeicher>(dienste.GetRequiredService<IZugangsSpeicher>());
        Assert.IsType<WindowsAnmeldedaten>(dienste.GetRequiredService<IAnmeldedaten>());
        Assert.IsType<WindowsAnmeldedaten>(dienste.GetRequiredService<IAnmeldedatenSchreiber>());
        Assert.NotNull(dienste.GetRequiredService<AppListenDienst>());
        Assert.Equal(Path.Combine(ordner, "credentials"), dienste.GetRequiredService<CaveaPfade>().AppListenOrdner);
        Assert.IsType<RegistryWindowsStart>(dienste.GetRequiredService<IWindowsStart>());
        Assert.IsType<WindowsUpdateSystem>(dienste.GetRequiredService<IUpdateSystem>());
        Assert.Same(dienste.GetRequiredService<UpdateDienst>(), dienste.GetRequiredService<IUpdateDienst>());
        Assert.Equal(ordner, dienste.GetRequiredService<CaveaPfade>().DatenOrdner);
        Assert.Equal(3, dienste.GetServices<Core.Emotes.IEmoteAnbieter>().Count());
    });

    private static ServiceProvider Bauen(Dispatcher dispatcher, Action<IServiceCollection>? vorher = null)
    {
        var sammlung = new ServiceCollection();
        sammlung.AddLogging();
        vorher?.Invoke(sammlung);

        // Fälschungen anstelle der Dienste aus Cavea.Core und Cavea.Wiedergabe.
        sammlung.AddSingleton<IEinstellungen>(new FakeEinstellungen());
        sammlung.AddSingleton(Substitute.For<IAnmeldedaten>());
        sammlung.AddSingleton(Substitute.For<IAnmeldedatenSchreiber>());
        sammlung.AddSingleton(Substitute.For<IWindowsStart>());
        sammlung.AddSingleton<IKanalliste>(new FakeKanalliste());
        sammlung.AddSingleton<ILiveStatusDienst>(new FakeLiveStatus());
        sammlung.AddSingleton<IChatDienst>(new FakeChatDienst());
        sammlung.AddSingleton<IStreamWiedergabeFabrik>(new FakeWiedergabeFabrik());
        sammlung.AddSingleton(Substitute.For<ITrackingPlaner>());
        sammlung.AddSingleton(Substitute.For<ITwitchAnmeldung>());
        sammlung.AddSingleton(Substitute.For<IHelixClient>());
        sammlung.AddSingleton(Substitute.For<IFluesterDienst>());
        sammlung.AddSingleton(Substitute.For<IKanalAufloeser>());
        sammlung.AddSingleton(Substitute.For<IWebProfil>());
        var verwaltung = Substitute.For<ISchattenplayerVerwaltung>();
        verwaltung.Status.Returns([]);
        sammlung.AddSingleton(verwaltung);

        var ordner = Path.Combine(Path.GetTempPath(), "cavea-tests", Guid.NewGuid().ToString("N"));
        sammlung.AddCaveaApp(new CaveaPfade(ordner, ordner), dispatcher);
        return sammlung.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
