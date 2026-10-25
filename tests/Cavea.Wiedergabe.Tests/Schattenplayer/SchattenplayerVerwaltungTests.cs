using System.Windows.Threading;
using Cavea.Core.Kanaele;
using Cavea.Core.Tracking;
using Cavea.Wiedergabe.Schattenplayer;
using Cavea.Wiedergabe.Tests.Hilfen;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Schattenplayer;

/// <summary>Jeder Test läuft auf einem eigenen UI-Thread mit echtem Dispatcher; die Zeit steuert ein FakeTimeProvider.</summary>
public sealed class SchattenplayerVerwaltungTests
{
    private static readonly Kanal A = new("1", "alpha", "Alpha");
    private static readonly Kanal B = new("2", "beta", "Beta");
    private static readonly Kanal C = new("3", "gamma", "Gamma");
    private static readonly Dictionary<string, Kanal> Alle = new() { [A.Id] = A, [B.Id] = B, [C.Id] = C };
    private static readonly TimeSpan Frist = TimeSpan.FromSeconds(30);

    [Fact]
    public void Zuteilung_wirkt_erst_nach_der_Ruhezeit() => AufUiThread(async u =>
    {
        u.Verwaltung.Anwenden(Zuteilung(A, B), Alle);
        await u.VergehenAsync(TimeSpan.FromMilliseconds(2999));
        Assert.Empty(u.Fabrik.Erzeugt);

        await u.VergehenAsync(TimeSpan.FromMilliseconds(1));

        Assert.Equal([A, B], u.Fabrik.Erzeugt.Select(p => p.Kanal));
        Assert.All(u.Fabrik.Erzeugt, p => Assert.True(p.Gestartet));
        Assert.Equal([(A, 1), (B, 2)], u.Verwaltung.Status.Select(s => (s.Kanal, s.Platz)));
        Assert.Equal(1, u.StatusMeldungen);
    });

    [Fact]
    public void Schnelles_Wechseln_startet_nur_den_letzten_Stand() => AufUiThread(async u =>
    {
        u.Verwaltung.Anwenden(Zuteilung(A), Alle);
        await u.VergehenAsync(TimeSpan.FromSeconds(2));
        u.Verwaltung.Anwenden(Zuteilung(B), Alle);
        await u.VergehenAsync(TimeSpan.FromSeconds(2));
        u.Verwaltung.Anwenden(Zuteilung(C), Alle);
        await u.VergehenAsync(TimeSpan.FromSeconds(3));

        Assert.Equal([C], u.Fabrik.Erzeugt.Select(p => p.Kanal));
    });

    [Fact]
    public void Dauerndes_Wechseln_wirkt_spaetestens_nach_der_Hoechstwartezeit() => AufUiThread(async u =>
    {
        for (var i = 0; i < 5; i++)
        {
            u.Verwaltung.Anwenden(Zuteilung(i % 2 == 0 ? A : B), Alle);
            await u.VergehenAsync(TimeSpan.FromSeconds(2));
        }

        Assert.Equal([A], u.Fabrik.Erzeugt.Select(p => p.Kanal));
    });

    [Fact]
    public void Platzwechsel_startet_keinen_Schattenplayer_neu() => AufUiThread(async u =>
    {
        await u.AngewendetMitAsync(Zuteilung(A, B));

        await u.AngewendetMitAsync(Zuteilung(B, A));

        Assert.Equal(2, u.Fabrik.Erzeugt.Count);
        Assert.All(u.Fabrik.Erzeugt, p => Assert.Equal(0, p.Freigaben));
        Assert.Equal([(B, 1), (A, 2)], u.Verwaltung.Status.Select(s => (s.Kanal, s.Platz)));
    });

    [Fact]
    public void Herausgefallener_Kanal_stoppt_neuer_startet_bleibender_laeuft_weiter() => AufUiThread(async u =>
    {
        await u.AngewendetMitAsync(Zuteilung(A, B));
        var a = u.Fabrik.Zu(A);
        var b = u.Fabrik.Zu(B);

        await u.AngewendetMitAsync(Zuteilung(A, C));

        Assert.Equal(0, a.Freigaben);
        Assert.Equal(1, b.Freigaben);
        Assert.True(u.Fabrik.Zu(C).Gestartet);
        Assert.Equal(3, u.Fabrik.Erzeugt.Count);
        Assert.Equal([(A, 1), (C, 2)], u.Verwaltung.Status.Select(s => (s.Kanal, s.Platz)));
    });

    [Fact]
    public void Leere_Zuteilung_stoppt_alle() => AufUiThread(async u =>
    {
        await u.AngewendetMitAsync(Zuteilung(A, B));

        await u.AngewendetMitAsync(TrackingZuteilung.Leer);

        Assert.All(u.Fabrik.Erzeugt, p => Assert.Equal(1, p.Freigaben));
        Assert.Empty(u.Verwaltung.Status);
    });

    [Fact]
    public void Abschalten_stoppt_sofort_und_Einschalten_startet_den_letzten_Stand() => AufUiThread(async u =>
    {
        await u.AngewendetMitAsync(Zuteilung(A));
        var meldungenVorher = u.StatusMeldungen;

        u.Verwaltung.Aktiv = false;

        Assert.False(u.Verwaltung.Aktiv);
        Assert.Equal(1, u.Fabrik.Zu(A).Freigaben);
        Assert.Empty(u.Verwaltung.Status);
        Assert.Equal(meldungenVorher + 1, u.StatusMeldungen);

        u.Verwaltung.Aktiv = true;

        Assert.Equal(2, u.Fabrik.Erzeugt.Count);
        Assert.True(u.Fabrik.Erzeugt[1].Gestartet);
    });

    [Fact]
    public void Abgeschaltet_startet_auch_eine_neue_Zuteilung_nicht() => AufUiThread(async u =>
    {
        u.Verwaltung.Aktiv = false;

        await u.AngewendetMitAsync(Zuteilung(A, B));

        Assert.Empty(u.Fabrik.Erzeugt);
    });

    [Fact]
    public void Abschalten_verwirft_eine_offene_Zuteilung() => AufUiThread(async u =>
    {
        u.Verwaltung.Anwenden(Zuteilung(A), Alle);

        u.Verwaltung.Aktiv = false;
        await u.VergehenAsync(TimeSpan.FromMinutes(1));

        Assert.Empty(u.Fabrik.Erzeugt);
    });

    [Fact]
    public void Kanal_ohne_Kanalobjekt_wird_nicht_gestartet() => AufUiThread(async u =>
    {
        u.Verwaltung.Anwenden(new TrackingZuteilung("unbekannt", A.Id), Alle);
        await u.VergehenAsync(SchattenplayerVerwaltung.Ruhezeit);

        Assert.Equal([A], u.Fabrik.Erzeugt.Select(p => p.Kanal));
        Assert.Equal(2, Assert.Single(u.Verwaltung.Status).Platz);
    });

    [Fact]
    public void Aenderungen_eines_Schattenplayers_landen_im_Status() => AufUiThread(async u =>
    {
        await u.AngewendetMitAsync(Zuteilung(A));
        var a = u.Fabrik.Zu(A);
        var zeitpunkt = u.Zeit.GetUtcNow();

        a.Zustand = SchattenplayerZustand.Zaehlt;
        a.MinutenGezaehlt = 3;
        a.LetzteMinute = zeitpunkt;
        a.Melden();

        Assert.Equal(new SchattenplayerStatus(A, 1, SchattenplayerZustand.Zaehlt, 3, zeitpunkt, null), Assert.Single(u.Verwaltung.Status));
        Assert.Equal(2, u.StatusMeldungen);

        a.Melden();
        Assert.Equal(2, u.StatusMeldungen);
    });

    [Fact]
    public void Fehlerhafter_Empfaenger_haelt_die_anderen_nicht_auf() => AufUiThread(async u =>
    {
        var spaeter = 0;
        u.Verwaltung.StatusGeaendert += (_, _) => throw new InvalidOperationException("Test");
        u.Verwaltung.StatusGeaendert += (_, _) => spaeter++;

        await u.AngewendetMitAsync(Zuteilung(A));

        Assert.Equal(1, spaeter);
        Assert.Single(u.Verwaltung.Status);
    });

    [Fact]
    public void Gestoppter_Schattenplayer_meldet_nichts_mehr() => AufUiThread(async u =>
    {
        await u.AngewendetMitAsync(Zuteilung(A));
        var a = u.Fabrik.Zu(A);
        await u.AngewendetMitAsync(TrackingZuteilung.Leer);
        var meldungen = u.StatusMeldungen;

        a.Zustand = SchattenplayerZustand.Zaehlt;
        a.Melden();

        Assert.Equal(meldungen, u.StatusMeldungen);
        Assert.Empty(u.Verwaltung.Status);
    });

    [Fact]
    public void Scheiternde_Erzeugung_laesst_die_anderen_laufen() => AufUiThread(async u =>
    {
        u.Fabrik.Scheitern.Add(A.Id);

        await u.AngewendetMitAsync(Zuteilung(A, B));

        Assert.Equal([B], u.Fabrik.Erzeugt.Select(p => p.Kanal));
        Assert.Equal(2, Assert.Single(u.Verwaltung.Status).Platz);
    });

    [Fact]
    public void Spaetere_Aenderung_der_uebergebenen_Kanaele_wirkt_nicht() => AufUiThread(async u =>
    {
        var kanaele = new Dictionary<string, Kanal> { [A.Id] = A };
        u.Verwaltung.Anwenden(Zuteilung(A), kanaele);

        kanaele.Clear();
        await u.VergehenAsync(SchattenplayerVerwaltung.Ruhezeit);

        Assert.Single(u.Fabrik.Erzeugt);
    });

    [Fact]
    public void Zugriff_von_einem_anderen_Thread_wirft_mit_klarer_Meldung() => AufUiThread(async u =>
    {
        var anwenden = await Task.Run(() => Record.Exception(() => u.Verwaltung.Anwenden(Zuteilung(A), Alle)));
        var aktiv = await Task.Run(() => Record.Exception(() => u.Verwaltung.Aktiv = false));
        var status = await Task.Run(() => Record.Exception(() => u.Verwaltung.Status));

        Assert.All(new[] { anwenden, aktiv, status }, fehler =>
        {
            var ausnahme = Assert.IsType<InvalidOperationException>(fehler);
            Assert.Contains("nur auf dem UI-Thread", ausnahme.Message, StringComparison.Ordinal);
        });
        Assert.True(u.Verwaltung.Aktiv);
    });

    [Fact]
    public void Freigabe_beendet_alle_und_sperrt_weitere_Aufrufe() => AufUiThread(async u =>
    {
        await u.AngewendetMitAsync(Zuteilung(A, B));

        await u.Verwaltung.DisposeAsync();

        Assert.All(u.Fabrik.Erzeugt, p => Assert.Equal(1, p.Freigaben));
        Assert.Empty(u.Verwaltung.Status);
        Assert.Throws<ObjectDisposedException>(() => u.Verwaltung.Anwenden(Zuteilung(A), Alle));
        Assert.Throws<ObjectDisposedException>(() => u.Verwaltung.Aktiv = false);
    });

    [Fact]
    public void Freigabe_ist_mehrfach_und_von_anderen_Threads_moeglich() => AufUiThread(async u =>
    {
        await u.AngewendetMitAsync(Zuteilung(A, B));

        await u.Verwaltung.DisposeAsync();
        await Task.Run(async () => await u.Verwaltung.DisposeAsync());
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () => await u.Verwaltung.DisposeAsync())));
        await u.Verwaltung.DisposeAsync();

        Assert.All(u.Fabrik.Erzeugt, p => Assert.Equal(1, p.Freigaben));
    });

    [Fact]
    public void Erste_Freigabe_von_einem_anderen_Thread_beendet_auf_dem_UI_Thread() => AufUiThread(async u =>
    {
        await u.AngewendetMitAsync(Zuteilung(A, B));
        var uiThread = Environment.CurrentManagedThreadId;

        await Task.Run(async () => await u.Verwaltung.DisposeAsync());

        Assert.All(u.Fabrik.Erzeugt, p => Assert.Equal(uiThread, p.FreigegebenAufThread));
        Assert.Empty(u.Verwaltung.Status);
    });

    [Fact]
    public async Task Freigabe_nach_dem_Ende_des_UI_Threads_wirft_nicht()
    {
        SchattenplayerVerwaltung? verwaltung = null;
        SchattenplayerAttrappen? fabrik = null;
        StaThread.Ausfuehren(
            async () =>
            {
                var u = new Umgebung();
                await u.AngewendetMitAsync(Zuteilung(A));
                (verwaltung, fabrik) = (u.Verwaltung, u.Fabrik);
            },
            Frist);

        await verwaltung!.DisposeAsync();
        await verwaltung.DisposeAsync();

        Assert.Equal(0, fabrik!.Zu(A).Freigaben);
    }

    private static TrackingZuteilung Zuteilung(Kanal platz1, Kanal? platz2 = null) => new(platz1.Id, platz2?.Id);

    private static void AufUiThread(Func<Umgebung, Task> test) =>
        StaThread.Ausfuehren(
            async () =>
            {
                var umgebung = new Umgebung();
                try
                {
                    await test(umgebung);
                }
                finally
                {
                    await umgebung.Verwaltung.DisposeAsync();
                }
            },
            Frist);

    /// <summary>Verwaltung samt Attrappen, gebunden an den Dispatcher des aktuellen (Test-UI-)Threads.</summary>
    private sealed class Umgebung
    {
        public Umgebung()
        {
            Verwaltung = new SchattenplayerVerwaltung(Fabrik, NullLogger.Instance, Zeit, Dispatcher.CurrentDispatcher);
            Verwaltung.StatusGeaendert += (_, _) => StatusMeldungen++;
        }

        public FakeTimeProvider Zeit { get; } = new();

        public SchattenplayerAttrappen Fabrik { get; } = new();

        public SchattenplayerVerwaltung Verwaltung { get; }

        public int StatusMeldungen { get; private set; }

        /// <summary>Lässt Zeit vergehen und den Dispatcher alles abarbeiten, was der Zeitgeber eingereiht hat.</summary>
        public async Task VergehenAsync(TimeSpan dauer)
        {
            Zeit.Advance(dauer);
            await StaThread.DispatcherLeerenAsync();
        }

        public Task AngewendetMitAsync(TrackingZuteilung zuteilung)
        {
            Verwaltung.Anwenden(zuteilung, Alle);
            return VergehenAsync(SchattenplayerVerwaltung.Ruhezeit);
        }
    }
}

internal sealed class SchattenplayerAttrappen : ISchattenplayerFabrik
{
    public List<SchattenplayerAttrappe> Erzeugt { get; } = [];

    public HashSet<string> Scheitern { get; } = [];

    public ISchattenplayer Erzeugen(Kanal kanal)
    {
        if (Scheitern.Contains(kanal.Id))
            throw new InvalidOperationException("Test");
        var player = new SchattenplayerAttrappe(kanal);
        Erzeugt.Add(player);
        return player;
    }

    public SchattenplayerAttrappe Zu(Kanal kanal) => Erzeugt.Last(p => p.Kanal == kanal);
}

internal sealed class SchattenplayerAttrappe(Kanal kanal) : ISchattenplayer
{
    public Kanal Kanal { get; } = kanal;

    public SchattenplayerZustand Zustand { get; set; } = SchattenplayerZustand.Startet;

    public int MinutenGezaehlt { get; set; }

    public DateTimeOffset? LetzteMinute { get; set; }

    public string? Fehlermeldung { get; set; }

    public bool Gestartet { get; private set; }

    public int Freigaben { get; private set; }

    public int? FreigegebenAufThread { get; private set; }

    public event EventHandler? Geaendert;

    public void Starten() => Gestartet = true;

    public ValueTask DisposeAsync()
    {
        Freigaben++;
        FreigegebenAufThread = Environment.CurrentManagedThreadId;
        return ValueTask.CompletedTask;
    }

    public void Melden() => Geaendert?.Invoke(this, EventArgs.Empty);
}
