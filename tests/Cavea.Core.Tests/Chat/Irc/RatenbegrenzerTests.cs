using Cavea.Core.Chat.Irc;
using Cavea.Core.Tests.Hilfen;
using Xunit;

namespace Cavea.Core.Tests.Chat.Irc;

public sealed class RatenbegrenzerTests
{
    private readonly TestUhr _zeit = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Zwanzig_Nachrichten_je_dreissig_Sekunden()
    {
        using var begrenzer = new Ratenbegrenzer(20, TimeSpan.FromSeconds(30), _zeit);
        for (var i = 0; i < 20; i++)
        {
            await begrenzer.WartenAsync(Ct);
            _zeit.Advance(TimeSpan.FromSeconds(1));
        }

        // Die erste Nachricht lag bei 0 s, jetzt ist es 20 s: Die 21. muss bis 30 s warten.
        var einundzwanzigste = begrenzer.WartenAsync(Ct);
        Assert.Equal([TimeSpan.FromSeconds(10)], _zeit.Restzeiten);
        _zeit.Advance(TimeSpan.FromSeconds(9));
        Assert.False(einundzwanzigste.IsCompleted);

        _zeit.Advance(TimeSpan.FromSeconds(1));
        await einundzwanzigste;

        // Das Fenster gleitet: Die zweite Nachricht (1 s) fällt nach 31 s heraus.
        var zweiundzwanzigste = begrenzer.WartenAsync(Ct);
        Assert.Equal([TimeSpan.FromSeconds(1)], _zeit.Restzeiten);
        Assert.False(zweiundzwanzigste.IsCompleted);
        _zeit.Advance(TimeSpan.FromSeconds(1));
        await zweiundzwanzigste;
    }

    [Fact]
    public async Task Wartende_kommen_streng_in_Reihenfolge()
    {
        using var begrenzer = new Ratenbegrenzer(2, TimeSpan.FromSeconds(10), _zeit);
        await begrenzer.WartenAsync(Ct);
        _zeit.Advance(TimeSpan.FromSeconds(1));
        await begrenzer.WartenAsync(Ct);

        Task[] wartende = [begrenzer.WartenAsync(Ct), begrenzer.WartenAsync(Ct), begrenzer.WartenAsync(Ct)];
        var reihenfolge = new List<int>();

        // Je frei werdendem Platz genau der nächste in der Schlange: bei 10 s, 11 s und 20 s.
        foreach (var schritt in new[] { 9, 1, 9 })
        {
            _zeit.Advance(TimeSpan.FromSeconds(schritt));
            var fertig = Enumerable.Range(0, 3).Where(i => wartende[i].IsCompleted && !reihenfolge.Contains(i)).ToList();
            Assert.Single(fertig);
            reihenfolge.Add(fertig[0]);
        }

        Assert.Equal([0, 1, 2], reihenfolge);
        await Task.WhenAll(wartende);
    }

    [Fact]
    public async Task Abbruch_gibt_den_Platz_in_der_Schlange_frei()
    {
        using var begrenzer = new Ratenbegrenzer(1, TimeSpan.FromSeconds(10), _zeit);
        await begrenzer.WartenAsync(Ct);
        using var abbruch = new CancellationTokenSource();

        var abgebrochen = begrenzer.WartenAsync(abbruch.Token);
        var danach = begrenzer.WartenAsync(Ct);
        await abbruch.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abgebrochen);
        _zeit.Advance(TimeSpan.FromSeconds(10));
        await danach;
    }

    [Fact]
    public async Task Abgebrochenes_Token_wartet_gar_nicht_erst()
    {
        using var begrenzer = new Ratenbegrenzer(1, TimeSpan.FromSeconds(10), _zeit);
        using var abbruch = new CancellationTokenSource();
        await abbruch.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => begrenzer.WartenAsync(abbruch.Token));

        // Nichts verbucht: Der nächste kommt sofort durch.
        await begrenzer.WartenAsync(Ct);
    }

    [Fact]
    public async Task Verwerfen_beendet_Wartende_und_den_Timer()
    {
        var begrenzer = new Ratenbegrenzer(1, TimeSpan.FromSeconds(10), _zeit);
        await begrenzer.WartenAsync(Ct);
        var wartend = begrenzer.WartenAsync(Ct);

        begrenzer.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => wartend);
        Assert.Empty(_zeit.Restzeiten);
        Assert.Throws<ObjectDisposedException>(() => { _ = begrenzer.WartenAsync(Ct); });
        begrenzer.Dispose();
    }
}
