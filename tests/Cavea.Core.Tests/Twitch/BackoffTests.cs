using Cavea.Core.Twitch;
using Xunit;

namespace Cavea.Core.Tests.Twitch;

public sealed class BackoffTests
{
    [Fact]
    public void Abstand_verdoppelt_sich_bis_zum_Maximum_mit_Jitter()
    {
        var backoff = new Backoff(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), new Random(42));

        var abstaende = Enumerable.Range(0, 10).Select(_ => backoff.Naechster().TotalSeconds).ToList();

        // Obere Grenze je Versuch; die untere Hälfte ist fest, die obere zufällig.
        double[] obergrenzen = [1, 2, 4, 8, 16, 30, 30, 30, 30, 30];
        for (var i = 0; i < abstaende.Count; i++)
            Assert.InRange(abstaende[i], obergrenzen[i] / 2, obergrenzen[i]);
    }

    [Fact]
    public void Zuruecksetzen_beginnt_wieder_beim_kleinsten_Abstand()
    {
        var backoff = new Backoff(TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(2), new Random(7));
        for (var i = 0; i < 6; i++)
            backoff.Naechster();

        backoff.Zuruecksetzen();

        Assert.InRange(backoff.Naechster().TotalSeconds, 0.5, 1);
    }

    [Fact]
    public void Ungueltige_Grenzen_werden_abgewiesen()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Backoff(TimeSpan.Zero, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Backoff(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1)));
    }
}
