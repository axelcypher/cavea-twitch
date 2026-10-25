using System.Net;
using System.Net.Http;
using Cavea.App.Bilder;
using Cavea.App.Infrastruktur;
using Cavea.Core.Ablage;
using Cavea.App.Tests.Hilfen;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace Cavea.App.Tests.Bilder;

public sealed class LruSpeicherTests
{
    [Fact]
    public void Verdraengt_den_am_laengsten_nicht_genutzten_Eintrag()
    {
        var speicher = new LruSpeicher<string, int>(2, 1000, _ => 1);
        speicher.Setzen("a", 1);
        speicher.Setzen("b", 2);
        speicher.TryGet("a", out _);

        speicher.Setzen("c", 3);

        Assert.True(speicher.Enthaelt("a"));
        Assert.False(speicher.Enthaelt("b"));
        Assert.True(speicher.Enthaelt("c"));
    }

    [Fact]
    public void Verdraengt_nach_Kosten_auch_wenn_sie_sich_spaeter_aendern()
    {
        var kosten = new Dictionary<string, long> { ["a"] = 10, ["b"] = 10 };
        var speicher = new LruSpeicher<string, string>(100, 50, k => kosten[k]);
        speicher.Setzen("a", "a");
        speicher.Setzen("b", "b");

        kosten["b"] = 45;
        speicher.KostenAktualisieren("b");

        Assert.False(speicher.Enthaelt("a"));
        Assert.Equal(45, speicher.Kosten);
    }

    [Fact]
    public void Der_neueste_Eintrag_bleibt_auch_wenn_er_allein_zu_teuer_ist()
    {
        var speicher = new LruSpeicher<string, long>(10, 5, wert => wert);

        speicher.Setzen("riesig", 100);

        Assert.True(speicher.Enthaelt("riesig"));
        Assert.Equal(1, speicher.Anzahl);
    }
}

[Collection(WpfSammlung.Name)]
public sealed class BildEintragTests
{
    [Fact]
    public void Laden_beginnt_erst_mit_dem_ersten_Abonnenten_und_nur_einmal()
    {
        var angestossen = 0;
        var eintrag = new BildEintrag(new Uri("https://cdn.test/a"), _ => angestossen++, null);
        Assert.Equal(0, angestossen);

        using (eintrag.Abonnieren((_, _) => { }))
        using (eintrag.Abonnieren((_, _) => { }))
        {
            Assert.Equal(1, angestossen);
            Assert.Equal(BildZustand.Laedt, eintrag.Zustand);
            Assert.Equal(2, eintrag.Abonnenten);
        }

        Assert.Equal(0, eintrag.Abonnenten);
    }

    [Fact]
    public void Animation_laeuft_im_gemeinsamen_Takt_nur_solange_jemand_zusieht()
    {
        var zeit = new FakeTimeProvider();
        var ui = new SofortUiThread();
        using var takt = new AnimationsTakt(zeit, ui);
        var eintrag = new BildEintrag(new Uri("https://cdn.test/anim"), _ => { }, takt);
        var meldungen = 0;
        var abo = eintrag.Abonnieren((_, _) => meldungen++);

        eintrag.Setzen(Animation(3, 100));
        Assert.True(takt.Laeuft);
        Assert.Equal(1, takt.AnzahlAktiv);
        var erstes = eintrag.Bild;

        zeit.Advance(TimeSpan.FromMilliseconds(100));
        Assert.NotSame(erstes, eintrag.Bild);
        Assert.Equal(2, meldungen);

        abo.Dispose();
        Assert.False(takt.Laeuft);
        Assert.Equal(0, takt.AnzahlAktiv);
    }

    [Fact]
    public void Gleiche_Emotes_zeigen_im_gemeinsamen_Takt_dasselbe_Einzelbild()
    {
        var zeit = new FakeTimeProvider();
        using var takt = new AnimationsTakt(zeit, new SofortUiThread());
        var erster = new BildEintrag(new Uri("https://cdn.test/x"), _ => { }, takt);
        var zweiter = new BildEintrag(new Uri("https://cdn.test/y"), _ => { }, takt);
        var daten = Animation(4, 50);
        using var abo1 = erster.Abonnieren((_, _) => { });
        erster.Setzen(daten);
        zeit.Advance(TimeSpan.FromMilliseconds(120));

        using var abo2 = zweiter.Abonnieren((_, _) => { });
        zweiter.Setzen(daten);
        zeit.Advance(TimeSpan.FromMilliseconds(40));

        Assert.Same(erster.Bild, zweiter.Bild);
        Assert.Same(daten.Einzelbilder[3], erster.Bild);
    }

    [Fact]
    public void Statische_Bilder_brauchen_keinen_Takt()
    {
        var zeit = new FakeTimeProvider();
        using var takt = new AnimationsTakt(zeit, new SofortUiThread());
        var eintrag = new BildEintrag(new Uri("https://cdn.test/s"), _ => { }, takt);
        using var abo = eintrag.Abonnieren((_, _) => { });

        eintrag.Setzen(Animation(1, 100));

        Assert.False(takt.Laeuft);
        Assert.Equal(BildZustand.Bereit, eintrag.Zustand);
    }

    internal static BildDaten Animation(int einzelbilder, int millisekunden) => WpfTestThread.Ausfuehren(() =>
    {
        var bilder = Enumerable.Range(0, einzelbilder)
            .Select(i =>
            {
                var bild = System.Windows.Media.Imaging.BitmapSource.Create(
                    1, 1, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, new[] { 0xFF000000u + (uint)i }, 4);
                bild.Freeze();
                return (System.Windows.Media.ImageSource)bild;
            })
            .ToArray();
        var zeitplan = einzelbilder > 1 ? new GifZeitplan([.. Enumerable.Repeat(TimeSpan.FromMilliseconds(millisekunden), einzelbilder)]) : null;
        return new BildDaten(bilder, zeitplan, 1, 1, 4L * einzelbilder);
    });
}

[Collection(WpfSammlung.Name)]
public sealed class BildCacheTests : IDisposable
{
    private readonly string _ordner = Path.Combine(Path.GetTempPath(), "cavea-tests", Guid.NewGuid().ToString("N"));
    private readonly ZaehlenderHandler _handler = new();

    public void Dispose()
    {
        if (Directory.Exists(_ordner))
            Directory.Delete(_ordner, recursive: true);
    }

    [Fact]
    public void Dieselbe_Adresse_ergibt_denselben_Eintrag()
    {
        using var cache = Cache();
        var adresse = new Uri("https://cdn.test/a.png");

        Assert.Same(cache.Holen(adresse), cache.Holen(adresse));
    }

    [Fact]
    public async Task Gleichzeitige_Anfragen_derselben_Adresse_laden_nur_einmal_und_landen_im_Plattencache()
    {
        _handler.Antwort = BildDekodiererTests.Png(2, 2);
        _handler.Verzoegerung = TimeSpan.FromMilliseconds(200);
        var adresse = new Uri("https://cdn.test/emote.png");

        // Ein Speicher für nur einen Eintrag: Der zweite Eintrag derselben Adresse entsteht, während der erste noch lädt.
        using var cache = Cache(maxEintraege: 1);
        var erster = cache.Holen(adresse);
        var bereit = new CountdownEvent(2);
        using var abo1 = erster.Abonnieren((_, _) => bereit.Signal());
        cache.Holen(new Uri("https://cdn.test/verdraengt.png"));
        var zweiter = cache.Holen(adresse);
        using var abo2 = zweiter.Abonnieren((_, _) => bereit.Signal());

        await Task.Run(() => bereit.Wait(TimeSpan.FromSeconds(10)), TestContext.Current.CancellationToken);

        Assert.NotSame(erster, zweiter);
        Assert.Equal(BildZustand.Bereit, erster.Zustand);
        Assert.Equal(BildZustand.Bereit, zweiter.Zustand);
        Assert.Equal(2, zweiter.PixelBreite);
        Assert.Equal(1, _handler.Anfragen);
        Assert.True(File.Exists(cache.PlattenPfad(adresse)));
    }
    [Fact]
    public async Task Plattencache_spart_den_Download_beim_naechsten_Start()
    {
        var adresse = new Uri("https://cdn.test/badge.png");
        Directory.CreateDirectory(Path.Combine(_ordner, "cache"));
        using (var vorher = Cache())
            await File.WriteAllBytesAsync(vorher.PlattenPfad(adresse), BildDekodiererTests.Png(4, 4), TestContext.Current.CancellationToken);

        using var cache = Cache();
        var eintrag = cache.Holen(adresse);
        var fertig = new TaskCompletionSource();
        using var abo = eintrag.Abonnieren((_, _) => fertig.TrySetResult());
        await fertig.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(BildZustand.Bereit, eintrag.Zustand);
        Assert.Equal(0, _handler.Anfragen);
    }

    [Fact]
    public async Task Fehlgeschlagene_Downloads_enden_als_Fehlgeschlagen_und_werden_nicht_sofort_wiederholt()
    {
        _handler.Status = HttpStatusCode.NotFound;
        var adresse = new Uri("https://cdn.test/fehlt.png");
        using var cache = Cache();
        var eintrag = cache.Holen(adresse);
        var fertig = new TaskCompletionSource();
        using var abo = eintrag.Abonnieren((_, _) => fertig.TrySetResult());
        await fertig.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(BildZustand.Fehlgeschlagen, eintrag.Zustand);
        Assert.Same(eintrag, cache.Holen(adresse));
    }

    [Fact]
    public async Task Aufraeumen_loescht_alte_Dateien_im_Plattencache()
    {
        var cacheOrdner = Path.Combine(_ordner, "cache");
        Directory.CreateDirectory(cacheOrdner);
        var alt = Path.Combine(cacheOrdner, "alt");
        var neu = Path.Combine(cacheOrdner, "neu");
        await File.WriteAllBytesAsync(alt, [1], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(neu, [1], TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(alt, DateTime.UtcNow - TimeSpan.FromDays(40));

        using var cache = Cache();
        await cache.AufraeumenAsync();

        Assert.False(File.Exists(alt));
        Assert.True(File.Exists(neu));
    }

    [Fact]
    public async Task Die_Liste_gemerkter_Fehlschlaege_bleibt_begrenzt()
    {
        _handler.Status = HttpStatusCode.NotFound;
        using var cache = Cache();
        var anzahl = BildCache.MaxGemerkteFehler + 50;
        using var fertig = new CountdownEvent(anzahl);
        var abos = new List<IDisposable>();
        for (var i = 0; i < anzahl; i++)
            abos.Add(cache.Holen(new Uri($"https://cdn.test/fehlt-{i}.png")).Abonnieren((_, _) => fertig.Signal()));

        await Task.Run(() => fertig.Wait(TimeSpan.FromSeconds(30)), TestContext.Current.CancellationToken);
        abos.ForEach(a => a.Dispose());

        Assert.Equal(0, fertig.CurrentCount);
        Assert.True(cache.AnzahlFehler <= BildCache.MaxGemerkteFehler, $"{cache.AnzahlFehler} gemerkte Fehlschläge");
    }

    private BildCache Cache(int maxEintraege = BildCache.MaxEintraegeImSpeicher)
    {
        var fabrik = Substitute.For<IHttpClientFactory>();
        fabrik.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(_handler, disposeHandler: false));
        var ui = new SofortUiThread();
        return new BildCache(fabrik, new CaveaPfade(_ordner, _ordner), new AnimationsTakt(TimeProvider.System, ui), ui, TimeProvider.System,
            NullLogger<BildCache>.Instance, maxEintraege);
    }

    private sealed class ZaehlenderHandler : HttpMessageHandler
    {
        private int _anfragen;

        public int Anfragen => _anfragen;

        public byte[] Antwort { get; set; } = [];

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public TimeSpan Verzoegerung { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _anfragen);
            if (Verzoegerung > TimeSpan.Zero)
                await Task.Delay(Verzoegerung, cancellationToken);
            return new HttpResponseMessage(Status) { Content = new ByteArrayContent(Antwort) };
        }
    }
}
