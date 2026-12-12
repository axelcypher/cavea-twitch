using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Cavea.Core.Tests.Twitch;

public sealed class ProfilbilderTests : IAsyncDisposable
{
    private readonly IHelixClient _helix = Substitute.For<IHelixClient>();
    private readonly ITwitchAnmeldung _anmeldung = Substitute.For<ITwitchAnmeldung>();
    private readonly HandUhr _uhr = new();
    private readonly List<string[]> _anfragen = [];
    private readonly Profilbilder _profilbilder;
    private int _ereignisse;

    public ProfilbilderTests()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _helix.NutzerNachIdAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(aufruf => Antwort(aufruf.ArgAt<IEnumerable<string>>(0)));
        _profilbilder = new Profilbilder(_helix, _anmeldung, _uhr, NullLogger<Profilbilder>.Instance);
        _profilbilder.Geaendert += (_, _) => Interlocked.Increment(ref _ereignisse);
    }

    public async ValueTask DisposeAsync() => await _profilbilder.DisposeAsync();

    [Fact]
    public async Task Fehlende_Kanaele_werden_zu_hoechstens_100_je_Anfrage_geladen()
    {
        var ids = Enumerable.Range(1, 250).Select(i => $"k{i}").ToList();

        await _profilbilder.AnfordernAsync([.. ids, "k1", ""]);

        Assert.Equal([100, 100, 50], _anfragen.Select(a => a.Length));
        Assert.Equal(ids, _anfragen.SelectMany(a => a));
        Assert.Equal(new Uri("https://bild.test/k250.png"), _profilbilder.Adresse("k250"));
        Assert.True(_profilbilder.Kennt("k1"));
        Assert.Equal(1, _ereignisse);
    }

    [Fact]
    public async Task Bekannte_Kanaele_werden_nicht_erneut_gefragt()
    {
        await _profilbilder.AnfordernAsync(["a", "b"]);

        await _profilbilder.AnfordernAsync(["b", "a", "c"]);
        await _profilbilder.AnfordernAsync(["a", "b", "c"]);

        Assert.Equal(2, _anfragen.Count);
        Assert.Equal(["c"], _anfragen[1]);
        Assert.Equal(2, _ereignisse);
    }

    [Fact]
    public async Task Ohne_Anmeldung_wird_nicht_gefragt()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgelaufen);

        await _profilbilder.AnfordernAsync(["a"]);

        Assert.Empty(_anfragen);
        Assert.False(_profilbilder.Kennt("a"));
        Assert.Null(_profilbilder.Adresse("a"));
    }

    [Fact]
    public async Task Kanaele_ohne_Treffer_gelten_als_nachgeschlagen()
    {
        await _profilbilder.AnfordernAsync(["gesperrt"]);
        await _profilbilder.AnfordernAsync(["gesperrt"]);

        Assert.Single(_anfragen);
        Assert.True(_profilbilder.Kennt("gesperrt"));
        Assert.Null(_profilbilder.Adresse("gesperrt"));
        Assert.Equal(0, _ereignisse);
    }

    [Fact]
    public async Task Nach_einem_Fehler_ruht_die_Abfrage_fuenf_Minuten()
    {
        _helix.NutzerNachIdAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Throws(new HelixFehler(503, "Twitch antwortet gerade nicht."));

        await _profilbilder.AnfordernAsync(["a"]);
        await _profilbilder.AnfordernAsync(["a"]);
        _uhr.Vorstellen(Profilbilder.Pause - TimeSpan.FromSeconds(1));
        await _profilbilder.AnfordernAsync(["a"]);

        await _helix.Received(1).NutzerNachIdAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>());
        Assert.False(_profilbilder.Kennt("a"));

        _helix.NutzerNachIdAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(aufruf => Antwort(aufruf.ArgAt<IEnumerable<string>>(0)));
        _uhr.Vorstellen(TimeSpan.FromSeconds(1));
        await _profilbilder.AnfordernAsync(["a"]);

        Assert.Equal(new Uri("https://bild.test/a.png"), _profilbilder.Adresse("a"));
        Assert.Equal(1, _ereignisse);
    }

    [Fact]
    public async Task Was_vor_einem_gescheiterten_Block_geladen_wurde_bleibt()
    {
        var ids = Enumerable.Range(1, 150).Select(i => $"k{i}").ToList();
        _helix.NutzerNachIdAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(
                aufruf => Antwort(aufruf.ArgAt<IEnumerable<string>>(0)),
                _ => throw new HttpRequestException("Netz weg"));

        await _profilbilder.AnfordernAsync(ids);

        Assert.True(_profilbilder.Kennt("k100"));
        Assert.False(_profilbilder.Kennt("k101"));
        Assert.Equal(1, _ereignisse);
    }

    [Fact]
    public async Task Laufende_Abfragen_werden_nicht_verdoppelt()
    {
        var antwort = new TaskCompletionSource<IReadOnlyList<TwitchNutzer>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _helix.NutzerNachIdAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()).Returns(antwort.Task);

        var erste = _profilbilder.AnfordernAsync(["a"]);
        var zweite = _profilbilder.AnfordernAsync(["a"]);
        antwort.SetResult([Nutzer("a")]);
        await Task.WhenAll(erste, zweite);

        await _helix.Received(1).NutzerNachIdAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>());
        Assert.Same(Task.CompletedTask, zweite);
        Assert.True(_profilbilder.Kennt("a"));
    }

    private Task<IReadOnlyList<TwitchNutzer>> Antwort(IEnumerable<string> ids)
    {
        var block = ids.ToArray();
        lock (_anfragen)
            _anfragen.Add(block);

        // Twitch liefert für gesperrte oder gelöschte Konten keinen Eintrag.
        return Task.FromResult<IReadOnlyList<TwitchNutzer>>([.. block.Where(id => id != "gesperrt").Select(Nutzer)]);
    }

    private static TwitchNutzer Nutzer(string id) =>
        new(id, $"login{id}", $"Name {id}", new Uri($"https://bild.test/{id}.png"), TestWerte.Start, null, null);
}
