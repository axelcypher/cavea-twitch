using Cavea.App.Start;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cavea.App.Tests.Start;

public sealed class EinzelinstanzTests
{
    private static readonly TimeSpan Frist = TimeSpan.FromSeconds(5);
    private readonly string _mutex = $@"Local\Cavea.Test.{Guid.NewGuid():N}";
    private readonly string _wecken = $@"Local\Cavea.Test.Wecken.{Guid.NewGuid():N}";

    [Fact]
    public void Die_erste_Instanz_ist_die_einzige_die_zweite_nicht()
    {
        using var erste = Instanz();
        using var zweite = Instanz();

        Assert.True(erste.IstErste);
        Assert.False(zweite.IstErste);
    }

    [Fact]
    public void Die_zweite_Instanz_weckt_die_erste()
    {
        using var erste = Instanz();
        using var geweckt = new ManualResetEventSlim();
        erste.Geweckt += (_, _) => geweckt.Set();
        erste.Zuhoeren();

        using (var zweite = Instanz())
            zweite.ErsteWecken();

        Assert.True(geweckt.Wait(Frist, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Ein_Weckruf_vor_dem_Zuhoeren_geht_nicht_verloren()
    {
        using var erste = Instanz();
        using (var zweite = Instanz())
            zweite.ErsteWecken();

        using var geweckt = new ManualResetEventSlim();
        erste.Geweckt += (_, _) => geweckt.Set();
        erste.Zuhoeren();

        Assert.True(geweckt.Wait(Frist, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Nach_dem_Beenden_der_ersten_ist_die_naechste_wieder_die_erste()
    {
        var erste = Instanz();
        erste.Zuhoeren();
        erste.Dispose();
        erste.Dispose();

        using var naechste = Instanz();

        Assert.True(naechste.IstErste);
    }

    [Fact]
    public void Nur_die_erste_Instanz_hoert_zu()
    {
        using var erste = Instanz();
        using var zweite = Instanz();

        Assert.Throws<InvalidOperationException>(zweite.Zuhoeren);
    }

    [Fact]
    public void Ein_fehlerhafter_Empfaenger_bringt_den_Weckruf_nicht_zum_Absturz()
    {
        using var erste = Instanz();
        using var geweckt = new ManualResetEventSlim();
        erste.Geweckt += (_, _) => throw new InvalidOperationException("kaputt");
        erste.Geweckt += (_, _) => geweckt.Set();
        erste.Zuhoeren();

        using (var zweite = Instanz())
            zweite.ErsteWecken();

        Assert.True(geweckt.Wait(Frist, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Scheitert_der_Aufbau_bleibt_nichts_belegt()
    {
        // Der Weck-Name ist schon als Mutex vergeben: Das Ereignis lässt sich nicht anlegen.
        using var fremd = new Mutex(false, _wecken);

        Assert.Throws<WaitHandleCannotBeOpenedException>(Instanz);

        // Der zuerst angelegte Mutex wurde wieder freigegeben: Die nächste Instanz ist die erste.
        using var naechste = new Einzelinstanz(_mutex, $@"Local\Cavea.Test.Wecken.{Guid.NewGuid():N}", NullLogger.Instance);
        Assert.True(naechste.IstErste);
    }

    [Fact]
    public void Nach_dem_Freigeben_wird_ein_neuer_Start_sofort_die_erste_Instanz()
    {
        // Wie beim Herunterfahren: Die Sperre fällt zuerst, während der Rest noch aufräumt.
        var laufende = Instanz();
        laufende.Zuhoeren();
        var geweckt = 0;
        laufende.Geweckt += (_, _) => Interlocked.Increment(ref geweckt);

        laufende.Dispose();
        using var neue = Instanz();

        Assert.True(neue.IstErste);
        Assert.Equal(0, Volatile.Read(ref geweckt));
    }

    private Einzelinstanz Instanz() => new(_mutex, _wecken, NullLogger.Instance);
}
