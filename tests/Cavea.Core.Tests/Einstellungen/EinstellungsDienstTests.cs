using Cavea.Core.Anmeldedaten;
using Cavea.Core.Einstellungen;
using Cavea.Core.Tests.Ablage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using E = Cavea.Core.Einstellungen.Einstellungen;

namespace Cavea.Core.Tests.Einstellungen;

public sealed class EinstellungsDienstTests : IDisposable
{
    private readonly TestAblage _ablage = new();
    private readonly FakeTimeProvider _zeit = new(new DateTimeOffset(2026, 10, 25, 9, 0, 0, TimeSpan.Zero));

    public void Dispose() => _ablage.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ohne_Datei_gelten_Standardwerte_und_Geaendert_kommt()
    {
        var dienst = Dienst();
        var meldungen = 0;
        dienst.Geaendert += (_, _) => meldungen++;

        await dienst.LadenAsync(Ct);

        Assert.Equal(new E(), dienst.Aktuell);
        Assert.Equal(1, meldungen);
        Assert.Empty(_ablage.DatenDateien());
    }

    [Fact]
    public async Task Aenderung_wird_gespeichert_gemeldet_und_wieder_geladen()
    {
        var dienst = Dienst();
        await dienst.LadenAsync(Ct);
        var meldungen = 0;
        dienst.Geaendert += (_, _) => meldungen++;

        await dienst.AendernAsync(e => e with { Lautstaerke = 35, ChatAndockseite = Andockseite.Links, Hervorhebungen = ["cavea"] }, Ct);

        Assert.Equal(1, meldungen);
        var neu = Dienst();
        await neu.LadenAsync(Ct);
        Assert.Equal(35, neu.Aktuell.Lautstaerke);
        Assert.Equal(Andockseite.Links, neu.Aktuell.ChatAndockseite);
        Assert.Equal(["cavea"], neu.Aktuell.Hervorhebungen);
    }

    [Fact]
    public async Task Alle_Felder_ueberstehen_Speichern_und_Laden()
    {
        var gesetzt = new E
        {
            TwitchClientId = "abc123",
            StreamlinkPfad = @"C:\Tools\streamlink.exe",
            Qualitaet = "720p60,best",
            NiedrigeLatenz = false,
            Lautstaerke = 12,
            ChatAndockseite = Andockseite.Unten,
            ChatGroesse = 420,
            ChatSichtbar = false,
            StandardLayout = MultiviewLayout.Raster,
            SeitenleisteEingeklappt = true,
            DurchscheinenderHintergrund = false,
            TrackingAktiv = false,
            VordergrundPlatzAktiv = false,
            ZeitstempelAnzeigen = false,
            Hervorhebungen = ["cavea", "pog"],
            ChatPuffer = 900,
            Fenster = new Fensterlage(-1900, 20, 1600, 900, true),
        };
        await Dienst().AendernAsync(_ => gesetzt, Ct);

        var neu = Dienst();
        await neu.LadenAsync(Ct);

        Assert.Equal(gesetzt with { Hervorhebungen = neu.Aktuell.Hervorhebungen }, neu.Aktuell);
        Assert.Equal(gesetzt.Hervorhebungen, neu.Aktuell.Hervorhebungen);
        Assert.True(neu.Aktuell.SeitenleisteEingeklappt);
        Assert.False(neu.Aktuell.DurchscheinenderHintergrund);
        Assert.Contains("\"seitenleisteEingeklappt\": true", await File.ReadAllTextAsync(_ablage.Pfade.EinstellungsDatei, Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Freigabe_ist_mehrfach_moeglich_und_sperrt_weitere_Aenderungen()
    {
        var dienst = Dienst();
        await dienst.AendernAsync(e => e with { Lautstaerke = 10 }, Ct);

        dienst.Dispose();
        dienst.Dispose();

        Assert.Equal(10, dienst.Aktuell.Lautstaerke);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => dienst.AendernAsync(e => e with { Lautstaerke = 11 }, Ct));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => dienst.LadenAsync(Ct));
    }

    [Fact]
    public async Task Datei_ist_lesbares_JSON_mit_Enum_Namen()
    {
        var dienst = Dienst();
        await dienst.AendernAsync(e => e with { StandardLayout = MultiviewLayout.Raster }, Ct);

        var json = await File.ReadAllTextAsync(_ablage.Pfade.EinstellungsDatei, Ct);

        Assert.Contains("\"standardLayout\": \"Raster\"", json, StringComparison.Ordinal);
        Assert.Contains("\"version\": 1", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Aenderung_ohne_Unterschied_speichert_und_meldet_nicht()
    {
        var dienst = Dienst();
        var meldungen = 0;
        dienst.Geaendert += (_, _) => meldungen++;

        await dienst.AendernAsync(e => e with { Lautstaerke = e.Lautstaerke }, Ct);

        Assert.Equal(0, meldungen);
        Assert.Empty(_ablage.DatenDateien());
    }

    [Fact]
    public async Task Aenderung_wird_auf_gueltige_Werte_beschnitten()
    {
        var dienst = Dienst();

        await dienst.AendernAsync(e => e with { Lautstaerke = 250, ChatPuffer = 10, ChatGroesse = 5000 }, Ct);

        Assert.Equal(100, dienst.Aktuell.Lautstaerke);
        Assert.Equal(100, dienst.Aktuell.ChatPuffer);
        Assert.Equal(1200, dienst.Aktuell.ChatGroesse);
    }

    [Fact]
    public async Task Werte_aus_der_Datei_werden_beschnitten_und_fehlende_ergaenzt()
    {
        await DateiSchreibenAsync("""
            {
              "version": 1,
              "lautstaerke": -20,
              "chatPuffer": 99999,
              "streamlinkPfad": "   ",
              "hervorhebungen": ["a", " a ", "", null, "B"],
              "unbekanntesFeld": true
            }
            """);
        var dienst = Dienst();

        await dienst.LadenAsync(Ct);

        Assert.Equal(0, dienst.Aktuell.Lautstaerke);
        Assert.Equal(5000, dienst.Aktuell.ChatPuffer);
        Assert.Equal("streamlink", dienst.Aktuell.StreamlinkPfad);
        Assert.Equal(["a", "B"], dienst.Aktuell.Hervorhebungen);
        Assert.Equal("best", dienst.Aktuell.Qualitaet);
        Assert.True(dienst.Aktuell.TrackingAktiv);
    }

    [Fact]
    public async Task Fehlende_Felder_behalten_die_dokumentierten_Standardwerte()
    {
        await DateiSchreibenAsync("{}");
        var dienst = Dienst();

        await dienst.LadenAsync(Ct);

        Assert.Equal(new E(), dienst.Aktuell);
    }

    [Theory]
    [InlineData(99)]
    [InlineData(0)]
    public async Task Fremde_Formatversion_wird_auf_die_aktuelle_gebracht(int version)
    {
        await DateiSchreibenAsync($$"""{ "version": {{version}}, "lautstaerke": 12 }""");
        var dienst = Dienst();

        await dienst.LadenAsync(Ct);

        Assert.Equal(E.AktuelleVersion, dienst.Aktuell.Version);
        Assert.Equal(12, dienst.Aktuell.Lautstaerke);
    }

    [Fact]
    public async Task Beschaedigte_Datei_ergibt_Standardwerte_und_eine_Sicherung()
    {
        await DateiSchreibenAsync("""{ "lautstaerke": "laut" }""");
        var dienst = Dienst();

        await dienst.LadenAsync(Ct);

        Assert.Equal(80, dienst.Aktuell.Lautstaerke);
        Assert.Contains(_ablage.DatenDateien(), d => d.StartsWith("einstellungen.json.defekt-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Gleichzeitige_Aenderungen_gehen_nicht_verloren()
    {
        var dienst = Dienst();
        await dienst.AendernAsync(e => e with { Lautstaerke = 0 }, Ct);

        await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => Task.Run(() => dienst.AendernAsync(e => e with { Lautstaerke = e.Lautstaerke + 1 }, Ct), Ct)));

        Assert.Equal(40, dienst.Aktuell.Lautstaerke);
        var neu = Dienst();
        await neu.LadenAsync(Ct);
        Assert.Equal(40, neu.Aktuell.Lautstaerke);
    }

    [Fact]
    public async Task Gescheitertes_Speichern_laesst_den_Stand_unveraendert()
    {
        var dienst = Dienst();
        Directory.CreateDirectory(_ablage.Pfade.EinstellungsDatei);
        var meldungen = 0;
        dienst.Geaendert += (_, _) => meldungen++;

        await Assert.ThrowsAnyAsync<Exception>(() => dienst.AendernAsync(e => e with { Lautstaerke = 10 }, Ct));

        Assert.Equal(80, dienst.Aktuell.Lautstaerke);
        Assert.Equal(0, meldungen);
    }

    [Fact]
    public async Task Fehlerhafter_Empfaenger_verhindert_die_Aenderung_nicht()
    {
        var dienst = Dienst();
        dienst.Geaendert += (_, _) => throw new InvalidOperationException("Test");

        await dienst.AendernAsync(e => e with { Lautstaerke = 10 }, Ct);

        Assert.Equal(10, dienst.Aktuell.Lautstaerke);
    }

    [Fact]
    public async Task Aenderung_ohne_Ergebnis_ist_ungueltig()
    {
        var dienst = Dienst();

        await Assert.ThrowsAsync<InvalidOperationException>(() => dienst.AendernAsync(_ => null!, Ct));
    }

    [Fact]
    public async Task Abbruch_vor_der_Aenderung_aendert_nichts()
    {
        var dienst = Dienst();
        using var abbruch = new CancellationTokenSource();
        await abbruch.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dienst.AendernAsync(e => e with { Lautstaerke = 1 }, abbruch.Token));

        Assert.Equal(80, dienst.Aktuell.Lautstaerke);
    }

    [Fact]
    public async Task Vorgaben_aus_den_Anmeldedaten_gehen_vor_und_werden_nie_gespeichert()
    {
        await DateiSchreibenAsync("""{ "twitchClientId": "gespeichert", "yamtrackAdresse": "https://alt.example.org", "lautstaerke": 50 }""");
        var dienst = new EinstellungsDienst(_ablage.Pfade, NullLogger<EinstellungsDienst>.Instance, _zeit,
            new ZugangsvorgabenQuelle(new Zugangsvorgaben("aus-anmeldedaten", "https://yamtrack.example.org", "token")));
        await dienst.LadenAsync(Ct);

        Assert.Equal("aus-anmeldedaten", dienst.Aktuell.TwitchClientId);
        Assert.Equal("https://yamtrack.example.org", dienst.Aktuell.YamtrackAdresse);

        // Änderungen an vorgegebenen Feldern bleiben ohne Wirkung; alles andere wird wie gewohnt gespeichert.
        await dienst.AendernAsync(e => e with { TwitchClientId = "neu", YamtrackAdresse = "https://neu.example.org", Lautstaerke = 30 }, Ct);

        Assert.Equal("aus-anmeldedaten", dienst.Aktuell.TwitchClientId);
        Assert.Equal(30, dienst.Aktuell.Lautstaerke);
        var gespeichert = Dienst();
        await gespeichert.LadenAsync(Ct);
        Assert.Equal("gespeichert", gespeichert.Aktuell.TwitchClientId);
        Assert.Equal("https://alt.example.org", gespeichert.Aktuell.YamtrackAdresse);
        Assert.Equal(30, gespeichert.Aktuell.Lautstaerke);
        Assert.DoesNotContain("aus-anmeldedaten", await File.ReadAllTextAsync(_ablage.Pfade.EinstellungsDatei, Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Eine_Aenderung_nur_an_vorgegebenen_Feldern_speichert_und_meldet_nichts()
    {
        var dienst = new EinstellungsDienst(_ablage.Pfade, NullLogger<EinstellungsDienst>.Instance, _zeit, new ZugangsvorgabenQuelle(new Zugangsvorgaben("vorgabe", null, null)));
        await dienst.LadenAsync(Ct);
        var meldungen = 0;
        dienst.Geaendert += (_, _) => meldungen++;

        await dienst.AendernAsync(e => e with { TwitchClientId = "anders" }, Ct);

        Assert.Equal(0, meldungen);
        Assert.False(File.Exists(_ablage.Pfade.EinstellungsDatei));
        Assert.Equal("vorgabe", dienst.Aktuell.TwitchClientId);
    }

    [Fact]
    public async Task Laden_liest_den_Tresor_nach_dem_eigenen_Verweis_der_gespeicherten_Einstellungen()
    {
        await DateiSchreibenAsync("""{ "twitchClientId": "gespeichert", "twitchClientIdVerweis": "vault:apps/windows/eigene/app#CLIENT_ID" }""");
        var anmeldedaten = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["apps/windows/eigene/app/CLIENT_ID"] = "aus-eigenem-pfad",
            ["apps/windows/cavea/oauth/CLIENT_ID"] = "aus-standard",
        };
        var quelle = new ZugangsvorgabenQuelle(new WoerterbuchAnmeldedaten(anmeldedaten), NullLogger<ZugangsvorgabenQuelle>.Instance);
        var dienst = new EinstellungsDienst(_ablage.Pfade, NullLogger<EinstellungsDienst>.Instance, _zeit, quelle);
        Assert.Null(quelle.Aktuell.TwitchClientId);

        await dienst.LadenAsync(Ct);

        Assert.Equal("aus-eigenem-pfad", dienst.Aktuell.TwitchClientId);
        Assert.Equal("apps/windows/eigene/app/CLIENT_ID", quelle.Aktuell.Herkunft(Zugang.TwitchClientId));
        Assert.Equal("vault:apps/windows/eigene/app#CLIENT_ID", dienst.Aktuell.TwitchClientIdVerweis);
    }

    [Fact]
    public async Task Ungueltige_und_auf_den_Standard_zeigende_Verweise_gelten_als_Standard()
    {
        await DateiSchreibenAsync("""{ "twitchClientIdVerweis": "vault:apps/../x#F", "yamtrackAdresseVerweis": "  credman:mein/eintrag ", "yamtrackTokenVerweis": "vault:apps/server/yamtrack/api-cavea#TOKEN" }""");
        var dienst = Dienst();

        await dienst.LadenAsync(Ct);

        Assert.Null(dienst.Aktuell.TwitchClientIdVerweis);
        Assert.Equal("credman:mein/eintrag", dienst.Aktuell.YamtrackAdresseVerweis);
        Assert.Null(dienst.Aktuell.YamtrackTokenVerweis);
    }

    [Fact]
    public async Task Der_Standard_Eintrag_als_credman_Name_gilt_als_Standard_ein_anderer_Name_nach_der_Regel_bleibt()
    {
        await DateiSchreibenAsync("""{ "twitchClientIdVerweis": "credman:apps/windows/cavea/oauth/CLIENT_ID", "yamtrackTokenVerweis": "credman:apps/server/yamtrack/zweite/TOKEN" }""");
        var dienst = Dienst();

        await dienst.LadenAsync(Ct);

        Assert.Null(dienst.Aktuell.TwitchClientIdVerweis);
        Assert.Equal("credman:apps/server/yamtrack/zweite/TOKEN", dienst.Aktuell.YamtrackTokenVerweis);
    }

    private EinstellungsDienst Dienst() => new(_ablage.Pfade, NullLogger<EinstellungsDienst>.Instance, _zeit);

    private async Task DateiSchreibenAsync(string json)
    {
        Directory.CreateDirectory(_ablage.Pfade.DatenOrdner);
        await File.WriteAllTextAsync(_ablage.Pfade.EinstellungsDatei, json, Ct);
    }
}

/// <summary>Ein Windows-Tresor aus einem Wörterbuch.</summary>
internal sealed class WoerterbuchAnmeldedaten(IReadOnlyDictionary<string, string> eintraege) : IAnmeldedaten
{
    public List<string> Gelesen { get; } = [];

    public string? Lesen(string ziel)
    {
        Gelesen.Add(ziel);
        return eintraege.TryGetValue(ziel, out var wert) ? wert : null;
    }

    public bool Vorhanden(string ziel) => eintraege.ContainsKey(ziel);
}
