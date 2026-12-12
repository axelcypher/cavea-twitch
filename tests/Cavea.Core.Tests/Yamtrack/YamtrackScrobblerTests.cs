using System.Text.Json;
using Cavea.Core.Tests.Ablage;
using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Twitch;
using Cavea.Core.Yamtrack;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using static Cavea.Core.Tests.Yamtrack.YamtrackWerte;
using EinstellungenDaten = Cavea.Core.Einstellungen.Einstellungen;

namespace Cavea.Core.Tests.Yamtrack;

public sealed class YamtrackScrobblerTests : IAsyncDisposable
{
    private readonly TestAblage _ablage = new();
    private readonly HandUhr _uhr = new();
    private readonly FalscherYamtrackClient _client = new();
    private readonly SpeicherTokenSpeicher _token = new("geheim");
    private readonly SpeicherEinstellungen _einstellungen = new(new EinstellungenDaten { YamtrackAktiv = true, YamtrackAdresse = "https://yamtrack.test" });
    private readonly IHelixClient _helix = Substitute.For<IHelixClient>();
    private readonly ITwitchAnmeldung _anmeldung = Substitute.For<ITwitchAnmeldung>();
    private readonly Profilbilder _profilbilder;
    private readonly List<YamtrackScrobbler> _scrobbler = [];

    public YamtrackScrobblerTests()
    {
        _helix.NutzerNachIdAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(aufruf => (IReadOnlyList<TwitchNutzer>)aufruf.ArgAt<IEnumerable<string>>(0)
                .Select(id => new TwitchNutzer(id, "login", "Name", new Uri($"https://bild.test/{id}.png"), TestWerte.Start, null, null))
                .ToList());
        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _profilbilder = new Profilbilder(_helix, _anmeldung, _uhr, NullLogger<Profilbilder>.Instance);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Gespielte_Minute_wird_gesendet_mit_Profilbild()
    {
        var scrobbler = await StartenAsync();
        scrobbler.Abgleichen([Stelle("tab", Xqc, Abspielzustand.Spielt)]);

        await Warten.BisAsync(() => scrobbler.KenntProfilbild(Xqc.Id), "Profilbild geladen");
        await LaufenAsync(scrobbler, TimeSpan.FromSeconds(60));

        await Warten.BisAsync(() => _client.Gesendet.Count == 1, "erster Bericht gesendet");
        var bericht = _client.Gesendet.Single();
        Assert.Equal((Xqc.Id, 1, "https://bild.test/71092938.png"), (bericht.KanalId, bericht.Minuten, bericht.Profilbild));
        Assert.Equal(1, _client.KontoAbfragen);
        await Warten.BisAsync(() => scrobbler.Status.Zustand == YamtrackZustand.Bereit, "Status bereit");
        Assert.Equal("Yamtrack: zählt 1 Stream", scrobbler.Status.Text);
    }

    [Fact]
    public async Task Ausgeschaltet_wird_nichts_gezaehlt()
    {
        await _einstellungen.AendernAsync(e => e with { YamtrackAktiv = false }, Ct);
        var scrobbler = await StartenAsync();

        scrobbler.Abgleichen([Stelle("tab", Xqc, Abspielzustand.Spielt)]);
        await LaufenAsync(scrobbler, TimeSpan.FromMinutes(3));
        await scrobbler.BeendenAsync(Ct);

        Assert.Empty(_client.Gesendet);
        Assert.Empty(scrobbler.Ausstehend);
        Assert.Equal(YamtrackZustand.Aus, scrobbler.Status.Zustand);
    }

    [Fact]
    public async Task Ohne_Token_ist_Yamtrack_nicht_eingerichtet()
    {
        await _token.SpeichernAsync(null, Ct);
        var scrobbler = await StartenAsync();

        scrobbler.Abgleichen([Stelle("tab", Xqc, Abspielzustand.Spielt)]);
        await LaufenAsync(scrobbler, TimeSpan.FromMinutes(2));

        Assert.False(scrobbler.HatToken);
        Assert.Equal(YamtrackZustand.NichtEingerichtet, scrobbler.Status.Zustand);
        Assert.Empty(scrobbler.Ausstehend);
    }

    [Fact]
    public async Task Unerreichbar_bleibt_der_letzte_Stand_je_Sitzung_gespeichert_und_geht_spaeter_raus()
    {
        _client.Fehler = new YamtrackFehler(YamtrackFehlerArt.Voruebergehend, "Yamtrack ist nicht erreichbar.");
        var scrobbler = await StartenAsync();
        scrobbler.Abgleichen([Stelle("tab", Xqc, Abspielzustand.Spielt)]);

        await LaufenAsync(scrobbler, TimeSpan.FromMinutes(12));
        await Warten.BisAsync(() => scrobbler.Status.Zustand == YamtrackZustand.Fehler, "Status Fehler");
        await Warten.BisAsync(() => GespeicherteDatei() is { } d && d.Berichte.Any(b => b.Minuten >= 10), "Stand gespeichert");

        var gespeichert = GespeicherteDatei()!;
        Assert.Equal("s1", Assert.Single(gespeichert.Berichte).SitzungsId);
        Assert.StartsWith("Yamtrack ist nicht erreichbar · 1 Bericht wartet", scrobbler.Status.Text, StringComparison.Ordinal);
        Assert.Empty(_client.Gesendet);

        // Netz wieder da: Der Wiederholungstimer sendet nur den neuesten Stand.
        _client.Fehler = null;
        _uhr.Vorstellen(TimeSpan.FromMinutes(16));
        _uhr.FaelligeAusloesen();
        await Warten.BisAsync(() => _client.Gesendet.Count == 1, "nachgeholter Bericht");
        Assert.True(_client.Gesendet.Single().Minuten >= 10);
        await Warten.BisAsync(() => GespeicherteDatei() is { Berichte.Count: 0 }, "Warteschlange leer gespeichert");
    }

    [Fact]
    public async Task Nach_einem_Absturz_gehen_ungemeldete_Minuten_beim_naechsten_Start_raus()
    {
        var erster = await StartenAsync();
        erster.Abgleichen([Stelle("tab", Xqc, Abspielzustand.Spielt)]);
        await LaufenAsync(erster, TimeSpan.FromSeconds(180));
        await Warten.BisAsync(() => GespeicherteDatei() is { Offen: [{ Minuten: 3 }] }, "offener Stand gespeichert");

        // Absturz: kein BeendenAsync, nur der Prozess ist weg.
        await erster.DisposeAsync();
        Assert.Equal(1, Assert.Single(_client.Gesendet).Minuten);

        var zweiter = await StartenAsync();

        await Warten.BisAsync(() => _client.Gesendet.Count == 2, "Stand aus dem Absturz gesendet");
        Assert.Equal(("s1", 3), (_client.Gesendet[1].SitzungsId, _client.Gesendet[1].Minuten));
        await Warten.BisAsync(() => zweiter.Ausstehend.Count == 0, "Warteschlange leer");
    }

    [Fact]
    public async Task Beenden_schliesst_alle_Sitzungen_und_sendet_den_Rest()
    {
        var scrobbler = await StartenAsync();
        scrobbler.Abgleichen([Stelle("a", Xqc, Abspielzustand.Spielt), Stelle("b", Papaplatte, Abspielzustand.Spielt)]);
        await LaufenAsync(scrobbler, TimeSpan.FromSeconds(150));

        await scrobbler.BeendenAsync(Ct);

        await Warten.BisAsync(() => _client.Gesendet.Count(b => b.Minuten == 3) == 2 && scrobbler.Ausstehend.Count == 0, "letzte Berichte");
        Assert.Equal(2, _client.Gesendet.Select(b => b.SitzungsId).Distinct().Count());

        // Nach dem Beenden zählt nichts mehr.
        scrobbler.Abgleichen([Stelle("a", Xqc, Abspielzustand.Spielt)]);
        Assert.Empty(scrobbler.Ausstehend);
    }

    [Fact]
    public async Task Ohne_Twitch_in_den_Scrobble_Typen_wird_nicht_gesendet()
    {
        _client.Konto = new YamtrackKonto("ich", 3, ["game"]);
        var scrobbler = await StartenAsync();
        scrobbler.Abgleichen([Stelle("tab", Xqc, Abspielzustand.Spielt)]);

        await LaufenAsync(scrobbler, TimeSpan.FromSeconds(60));

        await Warten.BisAsync(() => scrobbler.Status.Zustand == YamtrackZustand.Fehler, "Status Fehler");
        Assert.Contains("Twitch", scrobbler.Status.Text, StringComparison.Ordinal);
        Assert.Equal(0, _client.Versuche);
        Assert.Single(scrobbler.Ausstehend);
    }

    [Fact]
    public async Task Abgelehnter_Bericht_wird_verworfen_und_blockiert_die_uebrigen_nicht()
    {
        var scrobbler = await StartenAsync();
        _client.Fehler = new YamtrackFehler(YamtrackFehlerArt.Abgelehnt, "abgelehnt", 400, "session_conflict");
        scrobbler.Abgleichen([Stelle("tab", Xqc, Abspielzustand.Spielt)]);

        await LaufenAsync(scrobbler, TimeSpan.FromSeconds(60));

        await Warten.BisAsync(() => _client.Versuche == 1 && scrobbler.Ausstehend.Count == 0, "verworfen");
        Assert.NotEqual(YamtrackZustand.Fehler, scrobbler.Status.Zustand);
    }

    [Fact]
    public async Task Neues_Token_beendet_die_Wartezeit_nach_einem_Tokenfehler()
    {
        _client.Fehler = new YamtrackFehler(YamtrackFehlerArt.TokenUngueltig, "Yamtrack hat das Token abgelehnt.", 401);
        var scrobbler = await StartenAsync();
        scrobbler.Abgleichen([Stelle("tab", Xqc, Abspielzustand.Spielt)]);
        await LaufenAsync(scrobbler, TimeSpan.FromSeconds(60));
        await Warten.BisAsync(() => scrobbler.Status.Zustand == YamtrackZustand.Fehler, "Tokenfehler");

        _client.Fehler = null;
        await scrobbler.TokenSpeichernAsync("neu", Ct);

        await Warten.BisAsync(() => _client.Gesendet.Count == 1, "nach neuem Token gesendet");
        Assert.Equal("neu", _token.Token);
    }

    [Fact]
    public async Task Verbindung_testen_prueft_Adresse_Token_und_Twitch()
    {
        var scrobbler = await StartenAsync();

        Assert.False((await scrobbler.VerbindungTestenAsync("ftp://x", null, Ct)).Erfolgreich);
        var ok = await scrobbler.VerbindungTestenAsync("https://yamtrack.test", null, Ct);
        Assert.True(ok.Erfolgreich);
        Assert.Contains("ich", ok.Meldung, StringComparison.Ordinal);

        _client.Konto = new YamtrackKonto("ich", 3, ["game"]);
        var ohneTwitch = await scrobbler.VerbindungTestenAsync("https://yamtrack.test", "anderes", Ct);
        Assert.False(ohneTwitch.Erfolgreich);
        Assert.Contains("Twitch", ohneTwitch.Meldung, StringComparison.Ordinal);

        _client.Fehler = new YamtrackFehler(YamtrackFehlerArt.TokenUngueltig, "Yamtrack hat das Token abgelehnt.", 401);
        Assert.Equal("Yamtrack hat das Token abgelehnt.", (await scrobbler.VerbindungTestenAsync("https://yamtrack.test", null, Ct)).Meldung);
    }

    [Fact]
    public async Task Gespeicherte_Datei_enthaelt_nie_das_Token()
    {
        _client.Fehler = new YamtrackFehler(YamtrackFehlerArt.Voruebergehend, "weg");
        var scrobbler = await StartenAsync();
        scrobbler.Abgleichen([Stelle("tab", Xqc, Abspielzustand.Spielt)]);
        await LaufenAsync(scrobbler, TimeSpan.FromSeconds(90));
        await Warten.BisAsync(() => File.Exists(_ablage.Pfade.YamtrackWarteschlangeDatei), "Datei geschrieben");

        Assert.DoesNotContain("geheim", await File.ReadAllTextAsync(_ablage.Pfade.YamtrackWarteschlangeDatei, Ct), StringComparison.Ordinal);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var scrobbler in _scrobbler)
            await scrobbler.DisposeAsync();
        await _profilbilder.DisposeAsync();
        _ablage.Dispose();
    }

    private async Task<YamtrackScrobbler> StartenAsync()
    {
        var scrobbler = new YamtrackScrobbler(
            _client, _token, _einstellungen, _profilbilder, _ablage.Pfade, _uhr, NullLogger<YamtrackScrobbler>.Instance, Kennungen(), new Random(1));
        _scrobbler.Add(scrobbler);
        await scrobbler.StartenAsync(Ct);
        return scrobbler;
    }

    /// <summary>Stellt die Uhr im 30-Sekunden-Takt vor und ruft den Takt, wie es der Timer täte.</summary>
    private async Task LaufenAsync(YamtrackScrobbler scrobbler, TimeSpan dauer)
    {
        var ende = _uhr.Jetzt + dauer;
        while (_uhr.Jetzt < ende)
        {
            _uhr.Vorstellen(TimeSpan.FromSeconds(30));
            scrobbler.Takt();
            await Task.Yield();
        }
    }

    private WarteschlangenDatei? GespeicherteDatei()
    {
        try
        {
            var text = File.ReadAllBytes(_ablage.Pfade.YamtrackWarteschlangeDatei);
            return JsonSerializer.Deserialize(text, WarteschlangenJson.Default.WarteschlangenDatei);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }
}
