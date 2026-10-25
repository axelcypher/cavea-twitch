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
    public async Task Zu_spaeter_Timer_verliert_keine_Wartenden()
    {
        // Nachstellung aus Review 2: Der Timer feuert zu spät, und eine neue Anfrage kommt ihm zuvor.
        var uhr = new HandUhr();
        using var begrenzer = new Ratenbegrenzer(1, TimeSpan.FromSeconds(1), uhr);
        var a = begrenzer.WartenAsync(Ct);
        uhr.Vorstellen(TimeSpan.FromMilliseconds(500));
        var b = begrenzer.WartenAsync(Ct);
        Assert.True(a.IsCompletedSuccessfully);
        Assert.False(b.IsCompleted);
        Assert.Equal([TimeSpan.FromMilliseconds(500)], uhr.Restzeiten);

        uhr.Vorstellen(TimeSpan.FromMilliseconds(505));
        var c = begrenzer.WartenAsync(Ct);

        // B bekommt den frei gewordenen Platz sofort, C wartet hinter ihm mit gestelltem Timer.
        Assert.True(b.IsCompletedSuccessfully);
        Assert.False(c.IsCompleted);
        Assert.Equal([TimeSpan.FromSeconds(1)], uhr.Restzeiten);

        uhr.Vorstellen(TimeSpan.FromSeconds(1));
        uhr.FaelligeAusloesen();
        Assert.True(c.IsCompletedSuccessfully);
        Assert.Empty(uhr.Restzeiten);
        await Task.WhenAll(a, b, c);
    }

    [Fact]
    public void Sprung_der_Systemuhr_verschiebt_das_Fenster_nicht()
    {
        var uhr = new HandUhr();
        using var begrenzer = new Ratenbegrenzer(1, TimeSpan.FromSeconds(1), uhr);
        Assert.True(begrenzer.WartenAsync(Ct).IsCompletedSuccessfully);

        // Die Systemuhr springt eine Stunde zurück, die monotone Zeit läuft eine Sekunde weiter.
        uhr.SystemzeitVerstellen(TimeSpan.FromHours(-1));
        uhr.Vorstellen(TimeSpan.FromSeconds(1));

        Assert.True(begrenzer.WartenAsync(Ct).IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Abbruch_reicht_einen_frei_gewordenen_Platz_sofort_weiter()
    {
        var uhr = new HandUhr();
        using var begrenzer = new Ratenbegrenzer(1, TimeSpan.FromSeconds(1), uhr);
        using var abbruch = new CancellationTokenSource();
        await begrenzer.WartenAsync(Ct);
        var abgebrochen = begrenzer.WartenAsync(abbruch.Token);
        var danach = begrenzer.WartenAsync(Ct);

        // Der Platz ist frei, der Timer aber noch nicht gefeuert: Der Abbruch gibt ihn an den Nächsten.
        uhr.Vorstellen(TimeSpan.FromSeconds(2));
        await abbruch.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abgebrochen);
        Assert.True(danach.IsCompletedSuccessfully);
        Assert.Empty(uhr.Restzeiten);
    }

    [Fact]
    public async Task Kein_Wartender_ohne_Timer_und_die_Reihenfolge_haelt()
    {
        var uhr = new HandUhr();
        var fenster = TimeSpan.FromSeconds(2);
        const int Anzahl = 3;
        using var begrenzer = new Ratenbegrenzer(Anzahl, fenster, uhr);
        var zufall = new Random(4711);
        var offen = new List<(int Nummer, Task Aufgabe, CancellationTokenSource? Abbruch)>();
        var freigegeben = new List<(int Nummer, DateTimeOffset Um)>();
        var naechste = 0;
        var abgebrochen = 0;

        for (var schritt = 0; schritt < 5000; schritt++)
        {
            switch (zufall.Next(4))
            {
                case 0:
                    var abbruch = zufall.Next(3) == 0 ? new CancellationTokenSource() : null;
                    offen.Add((naechste++, begrenzer.WartenAsync(abbruch?.Token ?? CancellationToken.None), abbruch));
                    break;
                case 1:
                    uhr.Vorstellen(TimeSpan.FromMilliseconds(zufall.Next(0, 800)));
                    break;
                case 2:
                    uhr.FaelligeAusloesen();
                    break;
                case 3 when offen.FirstOrDefault(o => o.Abbruch is not null && !o.Aufgabe.IsCompleted) is { Abbruch: { } quelle }:
                    await quelle.CancelAsync();
                    break;
            }

            Ernten();
            Assert.True(offen.Count == 0 || uhr.Restzeiten.Count > 0, $"Schritt {schritt}: {offen.Count} Wartende, aber kein Timer.");
        }

        // Zum Schluss nur noch die Zeit laufen lassen: Alle kommen dran.
        while (offen.Count > 0)
        {
            uhr.Vorstellen(fenster);
            uhr.FaelligeAusloesen();
            Ernten();
        }

        Assert.Equal(naechste, freigegeben.Count + abgebrochen);
        Assert.True(freigegeben.Count > 500);
        Assert.Equal(freigegeben.Select(f => f.Nummer).Order(), freigegeben.Select(f => f.Nummer));
        for (var i = Anzahl; i < freigegeben.Count; i++)
            Assert.True(freigegeben[i].Um - freigegeben[i - Anzahl].Um >= fenster, $"Mehr als {Anzahl} Vorgänge im Fenster bei {i}.");

        void Ernten()
        {
            foreach (var eintrag in offen.Where(o => o.Aufgabe.IsCompleted).ToList())
            {
                offen.Remove(eintrag);
                eintrag.Abbruch?.Dispose();
                if (eintrag.Aufgabe.IsCompletedSuccessfully)
                    freigegeben.Add((eintrag.Nummer, uhr.Jetzt));
                else
                    abgebrochen += eintrag.Aufgabe.IsCanceled ? 1 : throw new InvalidOperationException("Unerwarteter Ausgang.");
            }
        }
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
