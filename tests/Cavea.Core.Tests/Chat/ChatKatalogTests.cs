using Cavea.Core.Chat;
using Cavea.Core.Emotes;
using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Chat;

public sealed class ChatKatalogTests : IAsyncDisposable
{
    private const string KanalId = "4711";

    private readonly TestUhr _zeit = new();
    private readonly ITwitchAnmeldung _anmeldung = TestWerte.Anmeldung();
    private readonly IHelixClient _helix = Substitute.For<IHelixClient>();
    private readonly IEmoteAnbieter _siebenTv = Anbieter(EmoteQuelle.SiebenTv);
    private readonly IEmoteAnbieter _bttv = Anbieter(EmoteQuelle.Bttv);
    private readonly ListenLogger<ChatKatalogTests> _logger = new();
    private readonly ChatKatalog _katalog;

    public ChatKatalogTests()
    {
        _helix.GlobaleBadgesAsync(Arg.Any<CancellationToken>()).Returns([Satz("premium", "Prime"), Satz("subscriber", "Abo global")]);
        _helix.KanalBadgesAsync(KanalId, Arg.Any<CancellationToken>()).Returns([Satz("subscriber", "Abo Kanal")]);
        _helix.NutzerEmotesAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns([TwitchEmotes.Erstellen("25", "Kappa", animiert: false)]);

        _siebenTv.GlobaleAsync(Arg.Any<CancellationToken>()).Returns([Emote("7g", "Global7", EmoteQuelle.SiebenTv), Emote("7h", "Hut", EmoteQuelle.SiebenTv)]);
        _siebenTv.KanalAsync(KanalId, Arg.Any<CancellationToken>()).Returns([Emote("7k", "KEKW", EmoteQuelle.SiebenTv)]);
        _bttv.GlobaleAsync(Arg.Any<CancellationToken>()).Returns([Emote("bg", "KEKW", EmoteQuelle.Bttv), Emote("bk", "Kappa", EmoteQuelle.Bttv)]);
        _bttv.KanalAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([]);

        // Reihenfolge der Anbieter absichtlich verdreht: Der Vorrang kommt aus der Quelle, nicht aus der Registrierung.
        _katalog = new ChatKatalog(_anmeldung, _helix, [_bttv, _siebenTv], _zeit, _logger);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _katalog.DisposeAsync();

    [Fact]
    public async Task Aufnahme_laedt_Kanal_Badges_Nutzer_Emotes_und_Kanal_Emotes_aller_Anbieter()
    {
        await _katalog.KanalAufnehmenAsync(KanalId, Ct);

        await _helix.Received(1).KanalBadgesAsync(KanalId, Arg.Any<CancellationToken>());
        await _helix.Received(1).NutzerEmotesAsync(KanalId, Arg.Any<CancellationToken>());
        await _siebenTv.Received(1).KanalAsync(KanalId, Arg.Any<CancellationToken>());
        await _bttv.Received(1).KanalAsync(KanalId, Arg.Any<CancellationToken>());
        await _helix.Received(1).GlobaleBadgesAsync(Arg.Any<CancellationToken>());

        var stand = _katalog.Stand(KanalId);
        Assert.Equal("Abo Kanal", stand.KanalBadges.Finden("subscriber", "0")!.Titel);
        Assert.Equal("Abo global", stand.GlobaleBadges.Finden("subscriber", "0")!.Titel);
        Assert.Equal("25", stand.Twitch.NachName("Kappa")!.Id);
        Assert.Equal("7k", stand.Drittanbieter.NachName("KEKW")!.Id);
        Assert.Equal("7g", stand.Drittanbieter.NachName("Global7")!.Id);
    }

    [Fact]
    public async Task Zweite_Aufnahme_laedt_nicht_noch_einmal()
    {
        await _katalog.KanalAufnehmenAsync(KanalId, Ct);
        await _katalog.KanalAufnehmenAsync(KanalId, Ct);

        await _helix.Received(1).KanalBadgesAsync(KanalId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Emotes_fuer_vereint_alle_Quellen_ohne_doppelte_Namen()
    {
        await _katalog.KanalAufnehmenAsync(KanalId, Ct);

        var emotes = _katalog.EmotesFuer(KanalId);

        Assert.Equal(["Kappa", "KEKW", "Global7", "Hut"], emotes.Select(e => e.Name));
        Assert.Equal(EmoteQuelle.Twitch, emotes.First(e => e.Name == "Kappa").Quelle);
        Assert.Equal(EmoteQuelle.SiebenTv, emotes.First(e => e.Name == "KEKW").Quelle);
        Assert.Equal(["Global7", "Hut", "KEKW", "Kappa"], _katalog.EmotesFuer("unbekannt").Select(e => e.Name));
    }

    [Fact]
    public async Task Ausfall_einer_Quelle_bei_der_Aufnahme_bleibt_ohne_Folgen()
    {
        _helix.KanalBadgesAsync(KanalId, Arg.Any<CancellationToken>()).Returns<IReadOnlyList<BadgeSatz>>(_ => throw new HelixFehler(0, "offline"));

        await _katalog.KanalAufnehmenAsync(KanalId, Ct);

        Assert.Null(_katalog.Stand(KanalId).KanalBadges.Finden("subscriber", "0"));
        Assert.Equal("7k", _katalog.Stand(KanalId).Drittanbieter.NachName("KEKW")!.Id);
        Assert.Contains(_logger.Eintraege, e => e.Stufe == LogLevel.Warning && e.Text.Contains("Badges", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Globale_Daten_und_Kanaele_werden_alle_dreissig_Minuten_aufgefrischt()
    {
        await _katalog.KanalAufnehmenAsync(KanalId, Ct);

        await AuffrischenAsync(ChatKatalog.Auffrischintervall);

        await _helix.Received(2).GlobaleBadgesAsync(Arg.Any<CancellationToken>());
        await _helix.Received(2).KanalBadgesAsync(KanalId, Arg.Any<CancellationToken>());
        await _siebenTv.Received(2).KanalAsync(KanalId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ausfall_beim_Auffrischen_laesst_bekannte_Emotes_stehen()
    {
        await _katalog.KanalAufnehmenAsync(KanalId, Ct);
        _siebenTv.GlobaleAsync(Arg.Any<CancellationToken>()).Returns([]);

        await AuffrischenAsync(ChatKatalog.Auffrischintervall);

        Assert.Contains(_katalog.EmotesFuer(KanalId), e => e.Name == "Global7");
    }

    [Fact]
    public async Task Fehlgeschlagene_globale_Badges_werden_nach_einer_Minute_neu_geladen()
    {
        _helix.GlobaleBadgesAsync(Arg.Any<CancellationToken>()).Returns<IReadOnlyList<BadgeSatz>>(_ => throw new HelixFehler(0, "offline"));
        await _katalog.KanalAufnehmenAsync(KanalId, Ct);

        await AuffrischenAsync(ChatKatalog.WiederholungNachFehler);

        await _helix.Received(2).GlobaleBadgesAsync(Arg.Any<CancellationToken>());
        // Nach einem Fehlschlag nur die globalen Daten, die Kanäle erst im regulären Takt.
        await _helix.Received(1).KanalBadgesAsync(KanalId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Entfernter_Kanal_wird_nicht_mehr_aufgefrischt()
    {
        await _katalog.KanalAufnehmenAsync(KanalId, Ct);

        _katalog.KanalEntfernen(KanalId);
        await AuffrischenAsync(ChatKatalog.Auffrischintervall);

        await _helix.Received(1).KanalBadgesAsync(KanalId, Arg.Any<CancellationToken>());
        Assert.Equal(BadgeTabelle.Leer, _katalog.Stand(KanalId).KanalBadges);
    }

    [Fact]
    public async Task Neu_laden_holt_die_Nutzer_Emotes_erneut()
    {
        await _katalog.KanalAufnehmenAsync(KanalId, Ct);
        _helix.NutzerEmotesAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns([TwitchEmotes.Erstellen("1", "Neu", animiert: false)]);

        await _katalog.AlleKanaeleNeuLadenAsync(Ct);

        Assert.Equal("1", _katalog.Stand(KanalId).Twitch.NachName("Neu")!.Id);
    }

    [Fact]
    public async Task Abgemeldet_fragt_Helix_nicht_und_warnt_nicht()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);

        await _katalog.KanalAufnehmenAsync(KanalId, Ct);
        await AuffrischenAsync(ChatKatalog.Auffrischintervall);

        Assert.Empty(_helix.ReceivedCalls());
        Assert.DoesNotContain(_logger.Eintraege, e => e.Stufe >= LogLevel.Warning);
        Assert.Equal("7k", _katalog.Stand(KanalId).Drittanbieter.NachName("KEKW")!.Id);
        await _siebenTv.Received(2).KanalAsync(KanalId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Abgelehnte_Anmeldung_erscheint_nur_auf_Debug_Stufe()
    {
        _helix.KanalBadgesAsync(KanalId, Arg.Any<CancellationToken>()).Returns<IReadOnlyList<BadgeSatz>>(_ => throw new TwitchAnmeldeFehler("abgelaufen"));

        await _katalog.KanalAufnehmenAsync(KanalId, Ct);

        Assert.DoesNotContain(_logger.Eintraege, e => e.Stufe >= LogLevel.Warning);
        Assert.Contains(_logger.Eintraege, e => e.Stufe == LogLevel.Debug && e.Ausnahme is TwitchAnmeldeFehler);
    }

    [Fact]
    public async Task Nach_der_Anmeldung_wird_Ausgelassenes_sofort_nachgeladen()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        await _katalog.KanalAufnehmenAsync(KanalId, Ct);
        Assert.Null(_katalog.Stand(KanalId).Twitch.NachName("Kappa"));

        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        await _katalog.AusgelassenesNachladenAsync(Ct);

        var stand = _katalog.Stand(KanalId);
        Assert.Equal("25", stand.Twitch.NachName("Kappa")!.Id);
        Assert.Equal("Abo Kanal", stand.KanalBadges.Finden("subscriber", "0")!.Titel);
        Assert.Equal("Abo global", stand.GlobaleBadges.Finden("subscriber", "0")!.Titel);

        // Ist nichts mehr ausgelassen, lädt ein weiterer Aufruf nichts.
        await _katalog.AusgelassenesNachladenAsync(Ct);
        await _helix.Received(1).KanalBadgesAsync(KanalId, Arg.Any<CancellationToken>());
        await _helix.Received(1).GlobaleBadgesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ohne_Ausgelassenes_laedt_das_Nachladen_nichts()
    {
        await _katalog.KanalAufnehmenAsync(KanalId, Ct);

        await _katalog.AusgelassenesNachladenAsync(Ct);

        await _helix.Received(1).KanalBadgesAsync(KanalId, Arg.Any<CancellationToken>());
        await _helix.Received(1).GlobaleBadgesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Verwerfen_beendet_das_Auffrischen()
    {
        await _katalog.KanalAufnehmenAsync(KanalId, Ct);

        await _katalog.DisposeAsync();

        Assert.Empty(_zeit.Restzeiten);
        Assert.Throws<ObjectDisposedException>(() => { _ = _katalog.KanalAufnehmenAsync("1", Ct); });
    }

    /// <summary>Stellt die Uhr auf den Auffrisch-Timer und wartet, bis die Runde fertig ist (der Timer ist neu gestellt).</summary>
    private async Task AuffrischenAsync(TimeSpan abstand)
    {
        await _zeit.VorstellenZuTimerAsync(rest => rest == abstand, "Auffrisch-Timer gestellt");
        await _zeit.TimerAsync(rest => rest == ChatKatalog.Auffrischintervall || rest == ChatKatalog.WiederholungNachFehler, "nächste Runde gestellt");
    }

    private static IEmoteAnbieter Anbieter(EmoteQuelle quelle)
    {
        var anbieter = Substitute.For<IEmoteAnbieter>();
        anbieter.Quelle.Returns(quelle);
        return anbieter;
    }

    private static Emote Emote(string id, string name, EmoteQuelle quelle) =>
        new(id, name, quelle, new Uri($"https://cdn.test/{id}/1"), new Uri($"https://cdn.test/{id}/2"), new Uri($"https://cdn.test/{id}/4"), false, false);

    private static BadgeSatz Satz(string satz, string titel) =>
        new(satz, [new BadgeVersion("0", titel, new Uri($"https://cdn.test/{satz}/1"), new Uri($"https://cdn.test/{satz}/2"), new Uri($"https://cdn.test/{satz}/3"))]);
}
