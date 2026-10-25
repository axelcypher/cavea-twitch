using Cavea.Core.Kanaele;
using Cavea.Core.Tracking;
using Cavea.Wiedergabe.Schattenplayer;
using Cavea.Wiedergabe.Tests.Hilfen;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Schattenplayer;

public sealed class SchattenplayerVerwaltungTests : IDisposable
{
    private static readonly Kanal A = new("1", "alpha", "Alpha");
    private static readonly Kanal B = new("2", "beta", "Beta");
    private static readonly Kanal C = new("3", "gamma", "Gamma");
    private static readonly Dictionary<string, Kanal> Alle = new() { [A.Id] = A, [B.Id] = B, [C.Id] = C };

    private readonly FakeTimeProvider _zeit = new();
    private readonly SchattenplayerAttrappen _fabrik = new();
    private readonly TestKontext _ui = new();
    private readonly SchattenplayerVerwaltung _verwaltung;
    private int _statusMeldungen;

    public SchattenplayerVerwaltungTests()
    {
        _verwaltung = new SchattenplayerVerwaltung(_fabrik, NullLogger.Instance, _zeit, _ui);
        _verwaltung.StatusGeaendert += (_, _) => _statusMeldungen++;
    }

    public void Dispose() => _verwaltung.DisposeAsync().AsTask().GetAwaiter().GetResult();

    [Fact]
    public void Zuteilung_wirkt_erst_nach_der_Ruhezeit()
    {
        _verwaltung.Anwenden(Zuteilung(A, B), Alle);
        Vergehen(TimeSpan.FromMilliseconds(2999));
        Assert.Empty(_fabrik.Erzeugt);

        Vergehen(TimeSpan.FromMilliseconds(1));

        Assert.Equal([A, B], _fabrik.Erzeugt.Select(p => p.Kanal));
        Assert.All(_fabrik.Erzeugt, p => Assert.True(p.Gestartet));
        Assert.Equal([(A, 1), (B, 2)], _verwaltung.Status.Select(s => (s.Kanal, s.Platz)));
        Assert.Equal(1, _statusMeldungen);
    }

    [Fact]
    public void Schnelles_Wechseln_startet_nur_den_letzten_Stand()
    {
        _verwaltung.Anwenden(Zuteilung(A), Alle);
        Vergehen(TimeSpan.FromSeconds(2));
        _verwaltung.Anwenden(Zuteilung(B), Alle);
        Vergehen(TimeSpan.FromSeconds(2));
        _verwaltung.Anwenden(Zuteilung(C), Alle);
        Vergehen(TimeSpan.FromSeconds(3));

        Assert.Equal([C], _fabrik.Erzeugt.Select(p => p.Kanal));
    }

    [Fact]
    public void Dauerndes_Wechseln_wirkt_spaetestens_nach_der_Hoechstwartezeit()
    {
        for (var i = 0; i < 5; i++)
        {
            _verwaltung.Anwenden(Zuteilung(i % 2 == 0 ? A : B), Alle);
            Vergehen(TimeSpan.FromSeconds(2));
        }

        Assert.Equal([A], _fabrik.Erzeugt.Select(p => p.Kanal));
    }

    [Fact]
    public void Platzwechsel_startet_keinen_Schattenplayer_neu()
    {
        AngewendetMit(Zuteilung(A, B));

        AngewendetMit(Zuteilung(B, A));

        Assert.Equal(2, _fabrik.Erzeugt.Count);
        Assert.All(_fabrik.Erzeugt, p => Assert.False(p.Freigegeben));
        Assert.Equal([(B, 1), (A, 2)], _verwaltung.Status.Select(s => (s.Kanal, s.Platz)));
    }

    [Fact]
    public void Herausgefallener_Kanal_stoppt_neuer_startet_bleibender_laeuft_weiter()
    {
        AngewendetMit(Zuteilung(A, B));
        var a = _fabrik.Zu(A);
        var b = _fabrik.Zu(B);

        AngewendetMit(Zuteilung(A, C));

        Assert.False(a.Freigegeben);
        Assert.True(b.Freigegeben);
        Assert.True(_fabrik.Zu(C).Gestartet);
        Assert.Equal(3, _fabrik.Erzeugt.Count);
        Assert.Equal([(A, 1), (C, 2)], _verwaltung.Status.Select(s => (s.Kanal, s.Platz)));
    }

    [Fact]
    public void Leere_Zuteilung_stoppt_alle()
    {
        AngewendetMit(Zuteilung(A, B));

        AngewendetMit(TrackingZuteilung.Leer);

        Assert.All(_fabrik.Erzeugt, p => Assert.True(p.Freigegeben));
        Assert.Empty(_verwaltung.Status);
    }

    [Fact]
    public void Abschalten_stoppt_sofort_und_Einschalten_startet_den_letzten_Stand()
    {
        AngewendetMit(Zuteilung(A));
        var meldungenVorher = _statusMeldungen;

        _verwaltung.Aktiv = false;

        Assert.False(_verwaltung.Aktiv);
        Assert.True(_fabrik.Zu(A).Freigegeben);
        Assert.Empty(_verwaltung.Status);
        Assert.Equal(meldungenVorher + 1, _statusMeldungen);

        _verwaltung.Aktiv = true;

        Assert.Equal(2, _fabrik.Erzeugt.Count);
        Assert.True(_fabrik.Erzeugt[1].Gestartet);
    }

    [Fact]
    public void Abgeschaltet_startet_auch_eine_neue_Zuteilung_nicht()
    {
        _verwaltung.Aktiv = false;

        AngewendetMit(Zuteilung(A, B));

        Assert.Empty(_fabrik.Erzeugt);
    }

    [Fact]
    public void Abschalten_verwirft_eine_offene_Zuteilung()
    {
        _verwaltung.Anwenden(Zuteilung(A), Alle);

        _verwaltung.Aktiv = false;
        Vergehen(TimeSpan.FromMinutes(1));

        Assert.Empty(_fabrik.Erzeugt);
    }

    [Fact]
    public void Kanal_ohne_Kanalobjekt_wird_nicht_gestartet()
    {
        _verwaltung.Anwenden(new TrackingZuteilung("unbekannt", A.Id), Alle);
        Vergehen(SchattenplayerVerwaltung.Ruhezeit);

        Assert.Equal([A], _fabrik.Erzeugt.Select(p => p.Kanal));
        Assert.Equal(2, Assert.Single(_verwaltung.Status).Platz);
    }

    [Fact]
    public void Aenderungen_eines_Schattenplayers_landen_im_Status()
    {
        AngewendetMit(Zuteilung(A));
        var a = _fabrik.Zu(A);
        var zeitpunkt = _zeit.GetUtcNow();

        a.Zustand = SchattenplayerZustand.Zaehlt;
        a.MinutenGezaehlt = 3;
        a.LetzteMinute = zeitpunkt;
        a.Melden();

        Assert.Equal(new SchattenplayerStatus(A, 1, SchattenplayerZustand.Zaehlt, 3, zeitpunkt, null), Assert.Single(_verwaltung.Status));
        Assert.Equal(2, _statusMeldungen);

        a.Melden();
        Assert.Equal(2, _statusMeldungen);
    }

    [Fact]
    public void Gestoppter_Schattenplayer_meldet_nichts_mehr()
    {
        AngewendetMit(Zuteilung(A));
        var a = _fabrik.Zu(A);
        AngewendetMit(TrackingZuteilung.Leer);
        var meldungen = _statusMeldungen;

        a.Zustand = SchattenplayerZustand.Zaehlt;
        a.Melden();

        Assert.Equal(meldungen, _statusMeldungen);
        Assert.Empty(_verwaltung.Status);
    }

    [Fact]
    public void Scheiternde_Erzeugung_laesst_die_anderen_laufen()
    {
        _fabrik.Scheitern.Add(A.Id);

        AngewendetMit(Zuteilung(A, B));

        Assert.Equal([B], _fabrik.Erzeugt.Select(p => p.Kanal));
        Assert.Equal(2, Assert.Single(_verwaltung.Status).Platz);
    }

    [Fact]
    public void Spaetere_Aenderung_der_uebergebenen_Kanaele_wirkt_nicht()
    {
        var kanaele = new Dictionary<string, Kanal> { [A.Id] = A };
        _verwaltung.Anwenden(Zuteilung(A), kanaele);

        kanaele.Clear();
        Vergehen(SchattenplayerVerwaltung.Ruhezeit);

        Assert.Single(_fabrik.Erzeugt);
    }

    [Fact]
    public async Task Freigabe_beendet_alle_und_sperrt_weitere_Aufrufe()
    {
        AngewendetMit(Zuteilung(A, B));

        await _verwaltung.DisposeAsync();

        Assert.All(_fabrik.Erzeugt, p => Assert.True(p.Freigegeben));
        Assert.Empty(_verwaltung.Status);
        Assert.Throws<ObjectDisposedException>(() => _verwaltung.Anwenden(Zuteilung(A), Alle));
        Assert.Throws<ObjectDisposedException>(() => _verwaltung.Aktiv = false);
        await _verwaltung.DisposeAsync();
    }

    [Fact]
    public void Ohne_UI_Thread_ist_die_Verwendung_ein_Fehler()
    {
        using var ohneKontext = new OhneKontext();
        var verwaltung = new SchattenplayerVerwaltung(_fabrik, NullLogger.Instance, _zeit);

        Assert.Throws<InvalidOperationException>(() => verwaltung.Anwenden(Zuteilung(A), Alle));
    }

    private static TrackingZuteilung Zuteilung(Kanal platz1, Kanal? platz2 = null) => new(platz1.Id, platz2?.Id);

    private void AngewendetMit(TrackingZuteilung zuteilung)
    {
        _verwaltung.Anwenden(zuteilung, Alle);
        Vergehen(SchattenplayerVerwaltung.Ruhezeit);
    }

    private void Vergehen(TimeSpan dauer)
    {
        _zeit.Advance(dauer);
        _ui.Abarbeiten();
    }

    private sealed class OhneKontext : IDisposable
    {
        private readonly SynchronizationContext? _vorher = SynchronizationContext.Current;

        public OhneKontext() => SynchronizationContext.SetSynchronizationContext(null);

        public void Dispose() => SynchronizationContext.SetSynchronizationContext(_vorher);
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

    public bool Freigegeben { get; private set; }

    public event EventHandler? Geaendert;

    public void Starten() => Gestartet = true;

    public ValueTask DisposeAsync()
    {
        Freigegeben = true;
        return ValueTask.CompletedTask;
    }

    public void Melden() => Geaendert?.Invoke(this, EventArgs.Empty);
}
