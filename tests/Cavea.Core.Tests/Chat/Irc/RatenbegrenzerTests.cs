using Cavea.Core.Chat.Irc;
using Cavea.Core.Tests.Twitch.Hilfen;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Cavea.Core.Tests.Chat.Irc;

public sealed class RatenbegrenzerTests
{
    private readonly FakeTimeProvider _zeit = new(TestWerte.Start);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ZwanzigNachrichtenJeDreissigSekunden()
    {
        var begrenzer = new Ratenbegrenzer(20, TimeSpan.FromSeconds(30), _zeit);
        for (var i = 0; i < 20; i++)
        {
            await begrenzer.WartenAsync(Ct);
            _zeit.Advance(TimeSpan.FromSeconds(1));
        }

        // Die erste Nachricht lag bei 0 s, jetzt ist es 20 s: Die 21. muss bis 30 s warten.
        var einundzwanzigste = begrenzer.WartenAsync(Ct);
        _zeit.Advance(TimeSpan.FromSeconds(9));
        await Warten.KurzAsync();
        Assert.False(einundzwanzigste.IsCompleted);

        _zeit.Advance(TimeSpan.FromSeconds(1));
        await einundzwanzigste;

        // Das Fenster gleitet: Die zweite Nachricht (1 s) ist nach 31 s draußen.
        var zweiundzwanzigste = begrenzer.WartenAsync(Ct);
        await Warten.KurzAsync();
        Assert.False(zweiundzwanzigste.IsCompleted);
        _zeit.Advance(TimeSpan.FromSeconds(1));
        await zweiundzwanzigste;
    }

    [Fact]
    public async Task BeitritteZwanzigJeZehnSekundenInReihenfolge()
    {
        var begrenzer = new Ratenbegrenzer(20, TimeSpan.FromSeconds(10), _zeit);
        for (var i = 0; i < 20; i++)
            await begrenzer.WartenAsync(Ct);

        var reihenfolge = new List<int>();
        var wartende = Enumerable.Range(0, 3).Select(async nummer =>
        {
            await begrenzer.WartenAsync(Ct);
            lock (reihenfolge)
                reihenfolge.Add(nummer);
        }).ToList();
        await Warten.KurzAsync();
        Assert.Empty(reihenfolge);

        _zeit.Advance(TimeSpan.FromSeconds(10));
        await Task.WhenAll(wartende);
        Assert.Equal(3, reihenfolge.Count);
    }

    [Fact]
    public async Task AbbruchBeendetDasWarten()
    {
        var begrenzer = new Ratenbegrenzer(1, TimeSpan.FromSeconds(10), _zeit);
        await begrenzer.WartenAsync(Ct);
        using var abbruch = new CancellationTokenSource();

        var wartend = begrenzer.WartenAsync(abbruch.Token);
        await abbruch.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wartend);
        _zeit.Advance(TimeSpan.FromSeconds(10));
        await begrenzer.WartenAsync(Ct);
    }

    [Fact]
    public void BackoffWaechstBisZumMaximumMitJitter()
    {
        var backoff = new Backoff(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), new Random(42));

        var abstaende = Enumerable.Range(0, 10).Select(_ => backoff.Naechster().TotalSeconds).ToList();

        double[] obergrenzen = [1, 2, 4, 8, 16, 30, 30, 30, 30, 30];
        for (var i = 0; i < abstaende.Count; i++)
            Assert.InRange(abstaende[i], obergrenzen[i] / 2, obergrenzen[i]);

        backoff.Zuruecksetzen();
        Assert.InRange(backoff.Naechster().TotalSeconds, 0.5, 1);
    }
}
