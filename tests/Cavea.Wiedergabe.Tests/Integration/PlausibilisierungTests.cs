using System.Diagnostics;
using System.Windows;
using Cavea.Core.Ablage;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Wiedergabe.Mpv;
using Cavea.Wiedergabe.Schattenplayer;
using Cavea.Wiedergabe.Stream;
using Cavea.Wiedergabe.Streamlink;
using Cavea.Wiedergabe.Tests.Hilfen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using SchattenplayerSeite = Cavea.Wiedergabe.Schattenplayer.Schattenplayer;

namespace Cavea.Wiedergabe.Tests.Integration;

/// <summary>
/// Manuelle Plausibilisierung gegen das echte libmpv, das installierte Streamlink, WebView2 und Twitch; laufen nur
/// ausdrücklich: <c>Cavea.Wiedergabe.Tests.exe -explicit only</c>. Der Kanal muss live sein (Umgebungsvariable
/// <c>CAVEA_TESTKANAL</c>, Standard „nooreax“).
/// </summary>
[Trait("Kategorie", "Integration")]
public sealed class PlausibilisierungTests(ITestOutputHelper ausgabe)
{
    private static readonly string Testkanal = Environment.GetEnvironmentVariable("CAVEA_TESTKANAL") ?? "nooreax";

    [Fact(Explicit = true)]
    public void Libmpv_laedt_mit_Client_API_2()
    {
        Assert.Null(LibmpvPruefung.Problem());
        var version = LibMpv.mpv_client_api_version();
        ausgabe.WriteLine($"libmpv Client-API {version >> 16}.{version & 0xFFFF}");
    }

    [Fact(Explicit = true)]
    public async Task Streamlink_liefert_eine_lokale_Adresse_und_raeumt_auf()
    {
        var logger = new TestLogger(ausgabe);
        var auftrag = new StreamlinkAuftrag(Testkanal, "worst", NiedrigeLatenz: true, "streamlink");
        int[] vorher = StreamlinkProzesse();

        var sitzung = await StreamlinkSitzung.StartenAsync(auftrag, logger, TimeProvider.System, TestContext.Current.CancellationToken);
        try
        {
            ausgabe.WriteLine($"Adresse: {sitzung.Adresse}");
            Assert.Equal("127.0.0.1", sitzung.Adresse.Host);
            Assert.False(sitzung.Ende.IsCompleted);
        }
        finally
        {
            await sitzung.DisposeAsync();
        }

        Assert.True(sitzung.Ende.IsCompleted);
        Assert.Empty(StreamlinkProzesse().Except(vorher));
    }

    [Fact(Explicit = true)]
    public async Task Streamlink_meldet_einen_nicht_sendenden_Kanal_als_offline()
    {
        var auftrag = new StreamlinkAuftrag("zzcaveatestoffline404", "best", NiedrigeLatenz: false, "streamlink");

        var fehler = await Assert.ThrowsAsync<StreamlinkFehler>(
            () => StreamlinkSitzung.StartenAsync(auftrag, new TestLogger(ausgabe), TimeProvider.System, TestContext.Current.CancellationToken));

        Assert.Equal(StreamlinkFehlerArt.Offline, fehler.Art);
    }

    [Fact(Explicit = true)]
    public async Task Qualitaeten_per_JSON()
    {
        var starter = new StreamlinkStarter(new TestLoggerFactory(ausgabe), TimeProvider.System);

        var qualitaeten = await starter.QualitaetenAsync(Testkanal, "streamlink", TestContext.Current.CancellationToken);

        ausgabe.WriteLine(string.Join(", ", qualitaeten));
        Assert.Contains("best", qualitaeten);
    }

    [Fact(Explicit = true)]
    public void Stream_spielt_im_MpvHost_und_alles_wird_beendet()
    {
        var einstellungen = Substitute.For<IEinstellungen>();
        einstellungen.Aktuell.Returns(new Einstellungen { Qualitaet = "worst", Lautstaerke = 0, NiedrigeLatenz = true });
        var fabrik = new StreamWiedergabeFabrik(einstellungen, new TestLoggerFactory(ausgabe), TimeProvider.System);
        Assert.True(fabrik.IstBereit(out var problem), problem);
        int[] vorher = StreamlinkProzesse();

        StaThread.Ausfuehren(
            async () =>
            {
                var host = new MpvHost();
                var fenster = new Window
                {
                    Content = host,
                    Width = 320,
                    Height = 180,
                    Left = -10000,
                    Top = -10000,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                };
                fenster.Show();

                var wiedergabe = fabrik.Erzeugen(new Kanal("0", Testkanal, Testkanal));
                var zustaende = new List<WiedergabeZustand>();
                wiedergabe.ZustandGeaendert += (_, _) =>
                {
                    lock (zustaende)
                        zustaende.Add(wiedergabe.Zustand);
                };
                try
                {
                    await wiedergabe.StartenAsync(host, TestContext.Current.CancellationToken);
                    var uhr = Stopwatch.StartNew();
                    while (wiedergabe.Zustand != WiedergabeZustand.Spielt && uhr.Elapsed < TimeSpan.FromSeconds(45))
                        await Task.Delay(200);
                    ausgabe.WriteLine($"Zustände: {string.Join(" → ", zustaende)}; Fehler: {wiedergabe.Fehlermeldung}");
                    Assert.Equal(WiedergabeZustand.Spielt, wiedergabe.Zustand);

                    await Task.Delay(3000);
                    Assert.Equal(WiedergabeZustand.Spielt, wiedergabe.Zustand);
                    ausgabe.WriteLine($"Qualitäten: {string.Join(", ", wiedergabe.VerfuegbareQualitaeten)}");

                    // Hintergrund-Tab: Video ab, Ton und Stream laufen weiter; danach wieder an.
                    wiedergabe.Sichtbar = false;
                    await Task.Delay(3000);
                    Assert.Equal(WiedergabeZustand.Spielt, wiedergabe.Zustand);
                    wiedergabe.Sichtbar = true;
                    await Task.Delay(3000);
                    Assert.Equal(WiedergabeZustand.Spielt, wiedergabe.Zustand);
                    ausgabe.WriteLine($"Zustände nach dem Umschalten der Sichtbarkeit: {string.Join(" → ", zustaende)}");
                }
                finally
                {
                    await wiedergabe.DisposeAsync();
                    fenster.Close();
                    host.Dispose();
                }

                Assert.Equal(WiedergabeZustand.Beendet, wiedergabe.Zustand);
            },
            TimeSpan.FromMinutes(2));

        Assert.Empty(StreamlinkProzesse().Except(vorher));
    }

    [Fact(Explicit = true)]
    public void Abgeschossenes_Streamlink_wird_neu_gestartet()
    {
        var einstellungen = Substitute.For<IEinstellungen>();
        einstellungen.Aktuell.Returns(new Einstellungen { Qualitaet = "worst", Lautstaerke = 0, NiedrigeLatenz = true });
        var fabrik = new StreamWiedergabeFabrik(einstellungen, new TestLoggerFactory(ausgabe), TimeProvider.System);
        int[] vorher = StreamlinkProzesse();

        StaThread.Ausfuehren(
            async () =>
            {
                var host = new MpvHost();
                var fenster = new Window { Content = host, Width = 320, Height = 180, Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false };
                fenster.Show();
                var wiedergabe = fabrik.Erzeugen(new Kanal("0", Testkanal, Testkanal));
                var zustaende = new List<WiedergabeZustand>();
                wiedergabe.ZustandGeaendert += (_, _) =>
                {
                    lock (zustaende)
                        zustaende.Add(wiedergabe.Zustand);
                };
                try
                {
                    await wiedergabe.StartenAsync(host, TestContext.Current.CancellationToken);
                    await BisAsync(() => wiedergabe.Zustand == WiedergabeZustand.Spielt, TimeSpan.FromSeconds(45));

                    foreach (var prozess in Process.GetProcessesByName("streamlink").Where(p => !vorher.Contains(p.Id)))
                        prozess.Kill(entireProcessTree: true);

                    await BisAsync(() => wiedergabe.Zustand == WiedergabeZustand.Fehler, TimeSpan.FromSeconds(30));
                    ausgabe.WriteLine($"Nach dem Abschuss: {wiedergabe.Fehlermeldung}");
                    await BisAsync(() => wiedergabe.Zustand == WiedergabeZustand.Spielt, TimeSpan.FromSeconds(60));
                    ausgabe.WriteLine($"Zustände: {string.Join(" → ", zustaende)}");
                }
                finally
                {
                    await wiedergabe.DisposeAsync();
                    fenster.Close();
                    host.Dispose();
                }
            },
            TimeSpan.FromMinutes(3));

        Assert.Empty(StreamlinkProzesse().Except(vorher));
    }

    /// <summary>
    /// Startet einen echten Schattenplayer (WebView2, Twitch-Kanalseite) und wartet auf das erste minute-watched des
    /// eigenen Kanals. Die Kanal-ID kommt aus <c>CAVEA_TESTKANAL_ID</c> (Standard: ID von „nooreax“).
    /// </summary>
    [Fact(Explicit = true)]
    public void Schattenplayer_zaehlt_die_erste_Minute()
    {
        var kanalId = Environment.GetEnvironmentVariable("CAVEA_TESTKANAL_ID") ?? "172312401";
        var wurzel = Path.Combine(Path.GetTempPath(), "cavea-tests", Guid.NewGuid().ToString("N"));
        var logger = new TestLoggerFactory(ausgabe);

        StaThread.Ausfuehren(
            async () =>
            {
                var profil = new WebProfil(new CaveaPfade(wurzel, wurzel), NullLogger<WebProfil>.Instance);
                var player = new SchattenplayerSeite(new Kanal(kanalId, Testkanal, Testkanal), profil, logger.CreateLogger("Schattenplayer"), TimeProvider.System);
                try
                {
                    player.Starten();
                    var uhr = Stopwatch.StartNew();
                    while (player.Zustand != SchattenplayerZustand.Zaehlt && uhr.Elapsed < TimeSpan.FromMinutes(3))
                        await Task.Delay(1000);
                    ausgabe.WriteLine($"Zustand {player.Zustand} nach {uhr.Elapsed:mm\\:ss}, Minuten {player.MinutenGezaehlt}, Fehler: {player.Fehlermeldung}");
                    Assert.Equal(SchattenplayerZustand.Zaehlt, player.Zustand);
                    Assert.False(await profil.IstBeiTwitchAngemeldetAsync());
                }
                finally
                {
                    await player.DisposeAsync();
                }
            },
            TimeSpan.FromMinutes(4));

        try
        {
            Directory.Delete(wurzel, recursive: true);
        }
        catch (IOException)
        {
            ausgabe.WriteLine($"Profilordner {wurzel} war noch belegt und bleibt liegen.");
        }
    }

    private static async Task BisAsync(Func<bool> bedingung, TimeSpan frist)
    {
        var uhr = Stopwatch.StartNew();
        while (!bedingung())
        {
            Assert.True(uhr.Elapsed < frist, $"Bedingung nicht innerhalb von {frist} erfüllt.");
            await Task.Delay(200);
        }
    }

    private static int[] StreamlinkProzesse() =>
        [.. Process.GetProcessesByName("streamlink").Select(p => p.Id)];

    private sealed class TestLoggerFactory(ITestOutputHelper ausgabe) : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName) => new TestLogger(ausgabe);

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class TestLogger(ITestOutputHelper ausgabe) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => NullLogger.Instance.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;
            try
            {
                ausgabe.WriteLine($"[{logLevel}] {formatter(state, exception)}{(exception is null ? string.Empty : " | " + exception.Message)}");
            }
            catch (InvalidOperationException)
            {
                // Nach dem Testende nimmt die Ausgabe nichts mehr an.
            }
        }
    }
}
