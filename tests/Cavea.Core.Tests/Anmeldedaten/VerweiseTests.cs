using Cavea.Core.Anmeldedaten;
using Cavea.Core.Updates;
using Xunit;
using E = Cavea.Core.Einstellungen.Einstellungen;

namespace Cavea.Core.Tests.Anmeldedaten;

public sealed class VerweiseTests
{
    [Fact]
    public void Die_Tabelle_enthaelt_die_Standardpfade_der_Spezifikation()
    {
        Assert.Equal(
            [
                ("apps/windows/cavea/oauth/CLIENT_ID", "apps/windows/cavea/oauth#CLIENT_ID", "cavea/twitch/clientid"),
                ("apps/server/yamtrack/api-cavea/URL", "apps/server/yamtrack/api-cavea#URL", "cavea/yamtrack-plus/url"),
                ("apps/server/yamtrack/api-cavea/TOKEN", "apps/server/yamtrack/api-cavea#TOKEN", "cavea/yamtrack-plus/apitoken"),
            ],
            Zugangstabelle.Alle.Select(e => (e.Standard.TresorName, e.Standard.Anzeige, e.AlterName)));
        Assert.Equal(Enum.GetValues<Zugang>(), Zugangstabelle.Alle.Select(e => e.Zugang));
        Assert.All(Enum.GetValues<Zugang>(), z => Assert.Equal(z, Zugangstabelle.Eintrag(z).Zugang));

        Assert.Equal("latinum/github/releases", UpdateQuelle.TokenZiel);
        Assert.Equal("apps/extern/github/latinum-releases-read#TOKEN", Zugangstabelle.UpdateTokenQuelle.Anzeige);
    }

    [Theory]
    [InlineData("vault:apps/server/yamtrack/api-cavea#TOKEN", "apps", "server/yamtrack/api-cavea", "TOKEN")]
    [InlineData("vault:secret/a#F", "secret", "a", "F")]
    [InlineData("vault:m_1/a.b/c-d/e/f/g/h/i#Feld.name_2", "m_1", "a.b/c-d/e/f/g/h/i", "Feld.name_2")]
    public void Gueltige_Vault_Verweise_ergeben_Quelle_und_Tresor_Namen(string verweis, string mount, string pfad, string feld)
    {
        var quelle = VaultQuelle.AusVerweis(verweis);

        Assert.NotNull(quelle);
        Assert.Equal((mount, pfad, feld), (quelle.Mount, quelle.Pfad, quelle.Feld));
        Assert.Equal($"{mount}/{pfad}/{feld}", quelle.TresorName);
        Assert.Equal(verweis, quelle.Verweis);
        Assert.Null(VaultQuelle.VerweisPruefen(verweis));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("apps/server/x#TOKEN")]
    [InlineData("Vault:apps/server/x#TOKEN")]
    [InlineData("vault:apps#TOKEN")]
    [InlineData("vault:apps/server/x")]
    [InlineData("vault:apps/server/x#")]
    [InlineData("vault:apps/server/x#A#B")]
    [InlineData("vault:/server/x#TOKEN")]
    [InlineData("vault:apps//x#TOKEN")]
    [InlineData("vault:apps/server/x/#TOKEN")]
    [InlineData("vault:./server#TOKEN")]
    [InlineData("vault:..#TOKEN")]
    [InlineData("vault:apps/../x#TOKEN")]
    [InlineData("vault:apps/./x#TOKEN")]
    [InlineData("vault:apps/data/x#TOKEN")]
    [InlineData("vault:apps/server x#TOKEN")]
    [InlineData("vault:apps/server/x#TO KEN")]
    [InlineData("vault:apps/ä#TOKEN")]
    [InlineData("vault:apps/a/b/c/d/e/f/g/h/i#TOKEN")]
    public void Ungueltige_Vault_Verweise_werden_abgelehnt(string? verweis)
    {
        Assert.Null(VaultQuelle.AusVerweis(verweis));
        Assert.NotNull(VaultQuelle.VerweisPruefen(verweis));
    }

    [Fact]
    public void Grenzen_fuer_Feld_und_Tresor_Namen()
    {
        Assert.NotNull(VaultQuelle.AusVerweis("vault:apps/x#" + new string('F', 64)));
        Assert.Null(VaultQuelle.AusVerweis("vault:apps/x#" + new string('F', 65)));

        // apps/ + Pfad + / + Feld: genau 256 Zeichen sind erlaubt, 257 nicht.
        var pfad = string.Join('/', Enumerable.Repeat(new string('p', 30), 8));
        var feld = new string('F', 256 - "apps/".Length - pfad.Length - 1);
        Assert.Equal(256, VaultQuelle.Erzeugen("apps", pfad, feld).TresorName.Length);
        Assert.NotNull(VaultQuelle.Pruefen("apps", pfad, feld + "F"));
        Assert.Throws<ArgumentException>(() => VaultQuelle.Erzeugen("apps", pfad, feld + "F"));
    }

    [Fact]
    public void Ein_Pfad_der_mit_data_beginnt_ist_falsch_data_allein_nicht()
    {
        Assert.NotNull(VaultQuelle.Pruefen("apps", "data/x", "F"));
        Assert.Null(VaultQuelle.Pruefen("apps", "data", "F"));
        Assert.Null(VaultQuelle.Pruefen("apps", "metadata/x", "F"));
    }

    [Fact]
    public void Zugangsverweis_leer_heisst_Standard_vault_und_credman_eigener_Eintrag()
    {
        var standard = Zugangstabelle.YamtrackToken.Standard;

        var leer = Zugangsverweis.Lesen("  ", standard);
        Assert.Equal(new Zugangsverweis(VerweisArt.Standard, "apps/server/yamtrack/api-cavea/TOKEN", standard), leer);
        Assert.True(leer!.InAppListe);

        var vault = Zugangsverweis.Lesen(" vault:apps/server/yamtrack/zweite#TOKEN ", standard);
        Assert.Equal(VerweisArt.Vault, vault!.Art);
        Assert.Equal("apps/server/yamtrack/zweite/TOKEN", vault.TresorName);
        Assert.True(vault.InAppListe);

        var credman = Zugangsverweis.Lesen("credman:mein/token", standard);
        Assert.Equal(new Zugangsverweis(VerweisArt.Credman, "mein/token", null), credman);
        Assert.False(credman!.InAppListe);

        Assert.Null(Zugangsverweis.Lesen("env:YAMTRACK_TOKEN", standard));
        Assert.Null(Zugangsverweis.Lesen("credman:", standard));
        Assert.Null(Zugangsverweis.Lesen("credman: x", standard));
        Assert.Null(Zugangsverweis.Lesen("credman:" + new string('x', 257), standard));
    }

    [Fact]
    public void Praefixe_sind_case_sensitiv()
    {
        Assert.NotNull(Zugangsverweis.Pruefen("Credman:x"));
        Assert.NotNull(Zugangsverweis.Pruefen("VAULT:apps/a#B"));
        Assert.Null(Zugangsverweis.Pruefen("  credman:x  "));
    }

    [Fact]
    public void Ein_Vault_Verweis_auf_den_Standardpfad_ist_der_Standard()
    {
        var standard = Zugangstabelle.TwitchClientId.Standard;
        const string Verweis = "vault:apps/windows/cavea/oauth#CLIENT_ID";

        Assert.Equal(Zugangsverweis.Standard(standard), Zugangsverweis.Lesen(Verweis, standard));
        Assert.Null(Zugangsverweis.Bereinigen(Verweis, standard));
        Assert.Equal("vault:apps/windows/cavea/oauth#ID", Zugangsverweis.Bereinigen(" vault:apps/windows/cavea/oauth#ID ", standard));
        Assert.Equal(VerweisArt.Standard, Zugangstabelle.Verweis(new E { TwitchClientIdVerweis = Verweis }, Zugang.TwitchClientId).Art);
    }

    [Theory]
    [InlineData("apps/windows/cavea/eigene/CLIENT_ID", "windows/cavea/eigene", "CLIENT_ID")]
    [InlineData("apps/server/yamtrack/zweite/TOKEN", "server/yamtrack/zweite", "TOKEN")]
    [InlineData("apps/x/F", "x", "F")]
    [InlineData("apps/a.b/c-d/e/f/g/h/i/j/Feld.name_2", "a.b/c-d/e/f/g/h/i/j", "Feld.name_2")]
    public void Ein_credman_Name_nach_der_Namensregel_gilt_wie_der_vault_Verweis(string name, string pfad, string feld)
    {
        var standard = Zugangstabelle.YamtrackToken.Standard;

        var quelle = VaultQuelle.AusRegelname(name);
        Assert.NotNull(quelle);
        Assert.Equal(("apps", pfad, feld, name), (quelle.Mount, quelle.Pfad, quelle.Feld, quelle.TresorName));

        var verweis = Zugangsverweis.Lesen("credman:" + name, standard);
        Assert.Equal(new Zugangsverweis(VerweisArt.Vault, name, quelle), verweis);
        Assert.Equal(Zugangsverweis.Lesen($"vault:apps/{pfad}#{feld}", standard), verweis);
        Assert.True(verweis!.InAppListe);
        Assert.Equal(Zugangstexte.Fehlt(name, $"apps/{pfad}#{feld}"), Zugangstexte.Fehlt(verweis));
        Assert.Equal("credman:" + name, Zugangsverweis.Bereinigen(" credman:" + name + " ", standard));
    }

    [Theory]
    [InlineData("mein/token")]
    [InlineData("apps")]
    [InlineData("applications/x/F")]
    [InlineData("apps-alt/x#F")]
    [InlineData("secret/x/F")]
    [InlineData("/apps/x/F")]
    [InlineData("latinum/github/releases")]
    public void Jeder_andere_credman_Name_bleibt_von_Hand_gepflegt_und_ohne_Quelle(string name)
    {
        var standard = Zugangstabelle.YamtrackToken.Standard;

        Assert.Null(VaultQuelle.AusRegelname(name));
        var verweis = Zugangsverweis.Lesen("credman:" + name, standard);
        Assert.Equal(new Zugangsverweis(VerweisArt.Credman, name, null), verweis);
        Assert.False(verweis!.InAppListe);
        Assert.Contains("von Hand gepflegt", Zugangstexte.Fehlt(verweis), StringComparison.Ordinal);
    }

    /// <summary>
    /// Ein Name unter <c>apps/</c> folgt der Namensregel oder ist ungültig: der abgetippte Platzhalter (die Vault-Quelle
    /// mit <c>#</c>), eine andere Schreibweise oder zu wenige Segmente nennten einen Eintrag, den Castellan nie anlegt.
    /// Die Meldung nennt beide richtigen Schreibweisen; ungültig gespeichert wird nichts (Standard).
    /// </summary>
    [Theory]
    [InlineData("apps/windows/cavea/oauth#CLIENT_ID")]
    [InlineData("apps/F")]
    [InlineData("apps#F")]
    [InlineData("Apps/x/F")]
    [InlineData("APPS/x/F")]
    [InlineData("apps/x/F/")]
    [InlineData("apps//x/F")]
    [InlineData("apps/./F")]
    [InlineData("apps/x/../F")]
    [InlineData("apps/data/x/F")]
    [InlineData("apps/x y/F")]
    [InlineData("apps/ä/F")]
    [InlineData("apps/x/F#G")]
    [InlineData("apps/a/b/c/d/e/f/g/h/i/F")]
    public void Ein_credman_Name_unter_apps_ausserhalb_der_Namensregel_ist_ungueltig(string name)
    {
        var standard = Zugangstabelle.TwitchClientId.Standard;

        Assert.Null(VaultQuelle.AusRegelname(name));
        var grund = Zugangsverweis.Pruefen("credman:" + name);
        Assert.NotNull(grund);
        Assert.Contains("apps/<pfad>/<FELD>", grund, StringComparison.Ordinal);
        Assert.Contains("vault:apps/<pfad>#<FELD>", grund, StringComparison.Ordinal);
        Assert.Null(Zugangsverweis.Lesen("credman:" + name, standard));
        Assert.Null(Zugangsverweis.Bereinigen("credman:" + name, standard));
    }

    [Fact]
    public void Grenzen_fuer_credman_Namen_nach_der_Namensregel()
    {
        Assert.NotNull(VaultQuelle.AusRegelname("apps/x/" + new string('F', 64)));
        Assert.Null(VaultQuelle.AusRegelname("apps/x/" + new string('F', 65)));
        Assert.Null(VaultQuelle.AusRegelname(null));

        // Genau 256 Zeichen sind ein Name nach der Regel; mehr lässt schon die Prüfung des credman:-Felds nicht zu.
        var pfad = string.Join('/', Enumerable.Repeat(new string('p', 30), 8));
        var name = $"apps/{pfad}/" + new string('F', 256 - "apps/".Length - pfad.Length - 1);
        Assert.Equal(256, name.Length);
        Assert.Equal(VerweisArt.Vault, Zugangsverweis.Lesen("credman:" + name, Zugangstabelle.YamtrackToken.Standard)!.Art);
        Assert.Null(Zugangsverweis.Lesen("credman:" + name + "F", Zugangstabelle.YamtrackToken.Standard));
    }

    [Fact]
    public void Der_Standard_Eintrag_als_credman_Name_ist_der_Standard()
    {
        foreach (var eintrag in Zugangstabelle.Alle)
        {
            var verweis = "credman:" + eintrag.Standard.TresorName;

            Assert.Equal(Zugangsverweis.Standard(eintrag.Standard), Zugangsverweis.Lesen(verweis, eintrag.Standard));
            Assert.Null(Zugangsverweis.Bereinigen(verweis, eintrag.Standard));
            Assert.Equal(VerweisArt.Standard, Zugangstabelle.Verweis(Verweishilfen.MitVerweis(new E(), eintrag.Zugang, verweis), eintrag.Zugang).Art);
        }

        // Groß- und Kleinschreibung zählt wie bei vault:: ein anderes Vault-Feld, also nicht der Standard.
        var anderesFeld = Zugangsverweis.Lesen("credman:apps/windows/cavea/oauth/client_id", Zugangstabelle.TwitchClientId.Standard);
        Assert.Equal((VerweisArt.Vault, "apps/windows/cavea/oauth#client_id"), (anderesFeld!.Art, anderesFeld.Quelle!.Anzeige));
        Assert.Equal(anderesFeld, Zugangsverweis.Lesen("vault:apps/windows/cavea/oauth#client_id", Zugangstabelle.TwitchClientId.Standard));
    }

    [Fact]
    public void Die_Testhilfe_MitVerweis_ist_das_Gegenstueck_zu_VerweisText()
    {
        foreach (var eintrag in Zugangstabelle.Alle)
        {
            var einstellungen = Verweishilfen.MitVerweis(new E(), eintrag.Zugang, "credman:x");
            Assert.All(Zugangstabelle.Alle, z => Assert.Equal(z == eintrag ? "credman:x" : null, Zugangstabelle.VerweisText(einstellungen, z.Zugang)));
        }
    }

    [Fact]
    public void Pruefen_und_Bereinigen_der_Verweisfelder()
    {
        Assert.Null(Zugangsverweis.Pruefen(null));
        Assert.Null(Zugangsverweis.Pruefen(""));
        Assert.Null(Zugangsverweis.Pruefen("credman:x"));
        Assert.Contains("vault:", Zugangsverweis.Pruefen("apps/x#F"), StringComparison.Ordinal);

        Assert.Null(Zugangsverweis.Bereinigen("   "));
        Assert.Null(Zugangsverweis.Bereinigen("vault:kaputt"));
        Assert.Equal("vault:apps/x#F", Zugangsverweis.Bereinigen("  vault:apps/x#F\t"));
    }

    [Fact]
    public void Die_Tabelle_loest_Verweise_aus_den_Einstellungen_auf_ungueltig_heisst_Standard()
    {
        var einstellungen = new E { TwitchClientIdVerweis = "vault:apps/a#B", YamtrackAdresseVerweis = "kaputt" };

        Assert.Equal("apps/a/B", Zugangstabelle.Verweis(einstellungen, Zugang.TwitchClientId).TresorName);
        Assert.Equal(VerweisArt.Standard, Zugangstabelle.Verweis(einstellungen, Zugang.YamtrackAdresse).Art);
        Assert.Equal(VerweisArt.Standard, Zugangstabelle.Verweis(einstellungen, Zugang.YamtrackToken).Art);
    }
}
