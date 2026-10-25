using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Cavea.App.Hauptfenster;
using Cavea.App.Infrastruktur;
using Cavea.App.Start;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Ablage;
using Cavea.Core.Chat;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Core.Tracking;
using Cavea.Core.Twitch;
using Cavea.Wiedergabe.Schattenplayer;
using Cavea.Wiedergabe.Stream;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Cavea.App.Tests.Start;

/// <summary>Startablauf mit dem echten Container der Oberfläche und Fälschungen für Kern, Twitch und Wiedergabe.</summary>
[Collection(WpfSammlung.Name)]
public sealed class StartAblaufTests : IAsyncDisposable
{
    private const string ClientId = "abcdefghij0123456789abcdefghij";

    private readonly ITwitchAnmeldung _anmeldung = Substitute.For<ITwitchAnmeldung>();
    private readonly IDialogDienst _dialoge = Substitute.For<IDialogDienst>();
    private readonly FakeLiveStatus _liveStatus = new();

    public ValueTask DisposeAsync() => _liveStatus.DisposeAsync();

    [Fact]
    public Task Abgebrochene_Einrichtung_beendet_die_App() => WpfTestThread.AusfuehrenAsync(async () =>
    {
        _dialoge.EinrichtungZeigen().Returns(false);
        await using var dienste = Bauen(new FakeEinstellungen());
        var start = dienste.GetRequiredService<StartAblauf>();

        Assert.False(await start.AusfuehrenAsync(_ => { }, CancellationToken.None));

        Assert.Null(start.Hauptfenster);
        _dialoge.DidNotReceive().AnmeldungZeigen();
    });

    [Fact]
    public Task Abgebrochene_Anmeldung_startet_das_Hauptfenster_abgemeldet() => WpfTestThread.AusfuehrenAsync(async () =>
    {
        _anmeldung.WiederherstellenAsync(Arg.Any<CancellationToken>()).Returns(false);
        _dialoge.AnmeldungZeigen().Returns(false);
        await using var dienste = Bauen(new FakeEinstellungen(new Einstellungen { TwitchClientId = ClientId }));
        var start = dienste.GetRequiredService<StartAblauf>();

        var ergebnis = await start.AusfuehrenAsync(Verstecken, CancellationToken.None);

        try
        {
            Assert.True(ergebnis);
            Assert.NotNull(start.Hauptfenster);
            Assert.True(start.Hauptfenster.IsVisible);
            Assert.False(start.Haupt!.IstApiAngemeldet);
            Assert.False(start.Haupt.Chat.IstAngemeldet);
            Assert.False(start.Haupt.Seitenleiste.IstAngemeldet);
            Assert.True(_liveStatus.Gestartet);
            _dialoge.Received(1).AnmeldungZeigen();
        }
        finally
        {
            await Schliessen(start);
        }
    });

    [Fact]
    public Task Ohne_Netz_startet_die_App_trotzdem() => WpfTestThread.AusfuehrenAsync(async () =>
    {
        _anmeldung.WiederherstellenAsync(Arg.Any<CancellationToken>()).Returns(Task.FromException<bool>(new HttpRequestException("kein Netz")));
        _dialoge.AnmeldungZeigen().Returns(false);
        await using var dienste = Bauen(new FakeEinstellungen(new Einstellungen { TwitchClientId = ClientId }));
        var start = dienste.GetRequiredService<StartAblauf>();

        try
        {
            Assert.True(await start.AusfuehrenAsync(Verstecken, CancellationToken.None));
            Assert.NotNull(start.Hauptfenster);
        }
        finally
        {
            await Schliessen(start);
        }
    });

    [Fact]
    public Task Wiederhergestellte_Anmeldung_braucht_keinen_Dialog() => WpfTestThread.AusfuehrenAsync(async () =>
    {
        _anmeldung.WiederherstellenAsync(Arg.Any<CancellationToken>()).Returns(true);
        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        await using var dienste = Bauen(new FakeEinstellungen(new Einstellungen { TwitchClientId = ClientId }));
        var start = dienste.GetRequiredService<StartAblauf>();

        try
        {
            Assert.True(await start.AusfuehrenAsync(Verstecken, CancellationToken.None));
            Assert.True(start.Haupt!.IstApiAngemeldet);
            _dialoge.DidNotReceive().AnmeldungZeigen();
        }
        finally
        {
            await Schliessen(start);
        }
    });

    private static void Verstecken(HauptFenster fenster)
    {
        fenster.WindowStartupLocation = WindowStartupLocation.Manual;
        fenster.WindowState = WindowState.Normal;
        fenster.Left = -20000;
        fenster.Top = -20000;
        fenster.ShowActivated = false;
        fenster.ShowInTaskbar = false;
    }

    private static async Task Schliessen(StartAblauf start)
    {
        if (start.Hauptfenster is { } fenster)
        {
            await start.Haupt!.BeendenAsync(null);
            fenster.Close();
        }

        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    }

    private ServiceProvider Bauen(FakeEinstellungen einstellungen)
    {
        var sammlung = new ServiceCollection();
        sammlung.AddLogging();
        sammlung.AddSingleton<IEinstellungen>(einstellungen);
        sammlung.AddSingleton<IKanalliste>(new FakeKanalliste(TestKanaele.A));
        sammlung.AddSingleton<ILiveStatusDienst>(_liveStatus);
        sammlung.AddSingleton<IChatDienst>(new FakeChatDienst());
        sammlung.AddSingleton<IStreamWiedergabeFabrik>(new FakeWiedergabeFabrik());
        var planer = Substitute.For<ITrackingPlaner>();
        planer.Planen(Arg.Any<TrackingLage>()).Returns(TrackingZuteilung.Leer);
        sammlung.AddSingleton(planer);
        sammlung.AddSingleton(_anmeldung);
        sammlung.AddSingleton(Substitute.For<IHelixClient>());
        sammlung.AddSingleton(Substitute.For<IFluesterDienst>());
        sammlung.AddSingleton(Substitute.For<IKanalAufloeser>());
        sammlung.AddSingleton(Substitute.For<IWebProfil>());
        var verwaltung = Substitute.For<ISchattenplayerVerwaltung>();
        verwaltung.Status.Returns([]);
        sammlung.AddSingleton(verwaltung);

        var ordner = Path.Combine(Path.GetTempPath(), "cavea-tests", Guid.NewGuid().ToString("N"));
        sammlung.AddCaveaApp(new CaveaPfade(ordner, ordner), Dispatcher.CurrentDispatcher);

        // Dialoge sind hier Attrappen; die letzte Registrierung gewinnt.
        sammlung.AddSingleton(_dialoge);
        return sammlung.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
