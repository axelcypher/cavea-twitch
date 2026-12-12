using Cavea.Core.Anmeldedaten;
using Cavea.Core.Tests.Einstellungen;
using Cavea.Core.Tests.Yamtrack;
using Cavea.Core.Yamtrack;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using E = Cavea.Core.Einstellungen.Einstellungen;

namespace Cavea.Core.Tests.Anmeldedaten;

public sealed class ZugangsvorgabenTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Laden_liest_die_Standard_Eintraege_nach_der_Namensregel_und_bereinigt_sie()
    {
        var anmeldedaten = Substitute.For<IAnmeldedaten>();
        anmeldedaten.Lesen("apps/windows/cavea/oauth/CLIENT_ID").Returns("  abc123 ");
        anmeldedaten.Lesen("apps/server/yamtrack/api-cavea/URL").Returns("https://yamtrack.example.org");
        anmeldedaten.Lesen("apps/server/yamtrack/api-cavea/TOKEN").Returns("   ");

        var vorgaben = Zugangsvorgaben.Laden(anmeldedaten, new E(), NullLogger.Instance);

        Assert.Equal("abc123", vorgaben.TwitchClientId);
        Assert.Equal("https://yamtrack.example.org", vorgaben.YamtrackAdresse);
        Assert.Null(vorgaben.YamtrackToken);
        Assert.Equal("apps/windows/cavea/oauth/CLIENT_ID", vorgaben.Herkunft(Zugang.TwitchClientId));
        Assert.Null(vorgaben.Herkunft(Zugang.YamtrackToken));
    }

    [Fact]
    public void Fehlt_der_neue_Eintrag_gilt_der_alte_Name_als_Ersatz_der_neue_geht_vor()
    {
        var tresor = new WoerterbuchAnmeldedaten(new Dictionary<string, string>
        {
            ["cavea/twitch/clientid"] = "alt-id",
            ["apps/server/yamtrack/api-cavea/URL"] = "https://neu.example.org",
            ["cavea/yamtrack-plus/url"] = "https://alt.example.org",
            ["cavea/yamtrack-plus/apitoken"] = "alt-token",
        });

        var vorgaben = Zugangsvorgaben.Laden(tresor, new E(), NullLogger.Instance);

        Assert.Equal("alt-id", vorgaben.TwitchClientId);
        Assert.Equal("cavea/twitch/clientid", vorgaben.Herkunft(Zugang.TwitchClientId));
        Assert.Equal("https://neu.example.org", vorgaben.YamtrackAdresse);
        Assert.Equal("apps/server/yamtrack/api-cavea/URL", vorgaben.Herkunft(Zugang.YamtrackAdresse));
        Assert.Equal("alt-token", vorgaben.YamtrackToken);
        Assert.DoesNotContain("cavea/yamtrack-plus/url", tresor.Gelesen);
    }

    [Fact]
    public void Ein_eigener_Pfad_liest_genau_seinen_Eintrag_ohne_Ersatz()
    {
        var tresor = new WoerterbuchAnmeldedaten(new Dictionary<string, string>
        {
            ["apps/windows/cavea/oauth/CLIENT_ID"] = "standard",
            ["cavea/yamtrack-plus/apitoken"] = "alt-token",
            ["mein/eigener"] = "von-hand",
        });
        var einstellungen = new E
        {
            TwitchClientIdVerweis = "vault:secret/twitch/cavea#ID",
            YamtrackAdresseVerweis = "credman:mein/eigener",
            YamtrackTokenVerweis = "vault:apps/server/yamtrack/zweite#TOKEN",
        };

        var vorgaben = Zugangsvorgaben.Laden(tresor, einstellungen, NullLogger.Instance);

        Assert.Null(vorgaben.TwitchClientId);
        Assert.Equal("von-hand", vorgaben.YamtrackAdresse);
        Assert.Equal("mein/eigener", vorgaben.Herkunft(Zugang.YamtrackAdresse));
        Assert.Null(vorgaben.YamtrackToken);
        Assert.Equal(["secret/twitch/cavea/ID", "mein/eigener", "apps/server/yamtrack/zweite/TOKEN"], tresor.Gelesen);
    }

    [Fact]
    public void Ein_Vault_Verweis_auf_den_Standardpfad_liest_wie_der_Standard_auch_den_alten_Namen()
    {
        // Gegenstück zum Review-Test (Versuch 1): Bereich „Zugangsdaten“ und Leselogik stimmen jetzt überein.
        var tresor = new WoerterbuchAnmeldedaten(new Dictionary<string, string> { ["cavea/twitch/clientid"] = "alt" });
        var einstellungen = new E { TwitchClientIdVerweis = "vault:apps/windows/cavea/oauth#CLIENT_ID" };

        var vorgaben = Zugangsvorgaben.Laden(tresor, einstellungen, NullLogger.Instance);

        Assert.Equal("alt", vorgaben.TwitchClientId);
        Assert.Contains("apps/windows/cavea/oauth/CLIENT_ID", AppListe.FuerCavea(einstellungen).Credentials.Select(c => c.Target));
    }

    [Fact]
    public void Ein_credman_Name_nach_der_Namensregel_liest_wie_der_vault_Verweis_der_Standard_Name_wie_der_Standard()
    {
        var tresor = new WoerterbuchAnmeldedaten(new Dictionary<string, string>
        {
            ["cavea/twitch/clientid"] = "alt-id",
            ["cavea/yamtrack-plus/apitoken"] = "alt-token",
            ["apps/server/yamtrack/zweite/URL"] = "https://zweite.example.org",
        });
        var einstellungen = new E
        {
            TwitchClientIdVerweis = "credman:apps/windows/cavea/oauth/CLIENT_ID",
            YamtrackAdresseVerweis = "credman:apps/server/yamtrack/zweite/URL",
            YamtrackTokenVerweis = "credman:apps/server/yamtrack/zweite/TOKEN",
        };

        var vorgaben = Zugangsvorgaben.Laden(tresor, einstellungen, NullLogger.Instance);

        // Der Standard-Name ist der Standard, samt Ersatz über den alten Namen; ein anderer Name nach der Regel liest
        // genau seinen Eintrag ohne Ersatz, wie ein vault:-Verweis.
        Assert.Equal(("alt-id", "cavea/twitch/clientid"), (vorgaben.TwitchClientId, vorgaben.Herkunft(Zugang.TwitchClientId)));
        Assert.Equal("https://zweite.example.org", vorgaben.YamtrackAdresse);
        Assert.Null(vorgaben.YamtrackToken);
        Assert.Equal(
            ["apps/windows/cavea/oauth/CLIENT_ID", "cavea/twitch/clientid", "apps/server/yamtrack/zweite/URL", "apps/server/yamtrack/zweite/TOKEN"],
            tresor.Gelesen);
    }

    [Fact]
    public void ToString_nennt_nur_die_Namen_der_Eintraege_nie_die_Werte()
    {
        var vorgaben = new Zugangsvorgaben("geheime-id", null, "geheimes-token");

        Assert.Equal("apps/windows/cavea/oauth/CLIENT_ID, apps/server/yamtrack/api-cavea/TOKEN", vorgaben.ToString());
        Assert.Equal("keine", Zugangsvorgaben.Keine.ToString());
    }

    [Fact]
    public void Die_Quelle_gilt_erst_nach_dem_Laden_feste_Vorgaben_bleiben()
    {
        var anmeldedaten = Substitute.For<IAnmeldedaten>();
        anmeldedaten.Lesen("apps/windows/cavea/oauth/CLIENT_ID").Returns("id");
        var quelle = new ZugangsvorgabenQuelle(anmeldedaten, NullLogger<ZugangsvorgabenQuelle>.Instance);
        Assert.Same(Zugangsvorgaben.Keine, quelle.Aktuell);

        var geladen = quelle.Laden(new E());

        Assert.Same(geladen, quelle.Aktuell);
        Assert.Equal("id", quelle.Aktuell.TwitchClientId);

        var fest = new Zugangsvorgaben("fest", null, null);
        var feste = new ZugangsvorgabenQuelle(fest);
        Assert.Same(fest, feste.Laden(new E()));
    }

    [Fact]
    public async Task Ein_vorgegebenes_Token_gilt_und_der_eigene_Speicher_bleibt_unberuehrt()
    {
        var speicher = new SpeicherTokenSpeicher("eigenes");
        var mitVorgabe = new YamtrackTokenMitVorgabe(new ZugangsvorgabenQuelle(new Zugangsvorgaben(null, null, "vorgabe")), speicher);

        Assert.Equal("vorgabe", await mitVorgabe.LadenAsync(Ct));
        await mitVorgabe.SpeichernAsync("anderes", Ct);
        await mitVorgabe.SpeichernAsync(null, Ct);

        Assert.Equal("eigenes", speicher.Token);
        Assert.Equal("vorgabe", await mitVorgabe.LadenAsync(Ct));
    }

    [Fact]
    public async Task Ohne_Vorgabe_reicht_der_Token_Speicher_alles_durch()
    {
        var speicher = new SpeicherTokenSpeicher("eigenes");
        var mitVorgabe = new YamtrackTokenMitVorgabe(new ZugangsvorgabenQuelle(Zugangsvorgaben.Keine), speicher);

        Assert.Equal("eigenes", await mitVorgabe.LadenAsync(Ct));
        await mitVorgabe.SpeichernAsync("neu", Ct);

        Assert.Equal("neu", speicher.Token);
    }
}
