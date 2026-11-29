using System.Text;
using System.Text.Json;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Tests.Ablage;
using Cavea.Core.Tests.Updates;
using Cavea.Core.Tests.Yamtrack;
using Cavea.Core.Updates;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using E = Cavea.Core.Einstellungen.Einstellungen;

namespace Cavea.Core.Tests.Anmeldedaten;

/// <summary>
/// Abgleichstest der gemeinsamen Spezifikation der Latinum-Apps: Für jedes Zugangsfeld aus <see cref="Zugangstabelle"/>
/// (in jeder Form des Verweises) und für das Update-Token steht der Eintrag, den der lesende Code wirklich im
/// Windows-Tresor anfragt, in der App-Liste, die <see cref="AppListenDienst"/> schreibt, mit demselben Tresor-Namen und
/// derselben Vault-Quelle. Der Test geht über die Leser (<see cref="ZugangsvorgabenQuelle"/>, <see cref="Updater"/>),
/// nicht über die Tabelle, damit eine Abweichung zwischen Lesen und Liste auffällt.
/// </summary>
/// <remarks>
/// Ausgenommen sind nur Einträge, die Castellan nicht füllen kann, und sie sind hier benannt:
/// <list type="bullet">
/// <item>Die alten Namen (<see cref="ZugangsEintrag.AlterName"/>, etwa <c>cavea/twitch/clientid</c>): Cavea liest sie
/// nur, wenn der Standard-Eintrag fehlt, und nur für ein Feld auf dem Standard; sie stehen nicht in der Liste
/// (<see cref="Alte_Namen_liest_Cavea_nur_ersatzweise_und_sie_stehen_nicht_in_der_Liste"/>).</item>
/// <item>Von Hand gepflegte <c>credman:</c>-Namen außerhalb der Namensregel
/// (<see cref="Ausnahme_credman_Namen_ausserhalb_der_Namensregel_liest_Cavea_aber_sie_stehen_nicht_in_der_Liste"/>).</item>
/// <item>Die Yamtrack-Einträge (neue und alte Namen) bei ausgeschaltetem Yamtrack: Der Leser fragt sie trotzdem an,
/// die Liste nennt nur Felder eingeschalteter Integrationen. Die Werte belegen dann nur die Einstellungen vor (Felder
/// „vorgegeben“); melden kann Cavea erst mit eingeschaltetem Yamtrack, und dann stehen die Einträge in der Liste
/// (<see cref="Ausnahme_bei_ausgeschaltetem_Yamtrack_fehlen_nur_die_Yamtrack_Eintraege_in_der_Liste"/>).</item>
/// </list>
/// Eine Vault-Anmeldung liest Cavea nicht, dafür gibt es keine Ausnahme. In den übrigen Fällen ist Yamtrack
/// eingeschaltet.
/// </remarks>
public sealed class AbgleichTests
{
    /// <summary>Die Formen, in denen ein Zugangsfeld auf einen Eintrag zeigt.</summary>
    public enum Form
    {
        /// <summary>Feld leer: der Standard.</summary>
        Leer,

        /// <summary><c>vault:</c> genau auf den Standardpfad; gilt als Standard.</summary>
        VaultAufStandard,

        /// <summary><c>credman:</c> mit genau dem Standard-Eintrag; gilt als Standard.</summary>
        CredmanAufStandard,

        /// <summary><c>vault:</c> auf einen eigenen Pfad.</summary>
        VaultEigenerPfad,

        /// <summary><c>credman:apps/&lt;pfad&gt;/&lt;FELD&gt;</c>: ein anderer Name nach der Namensregel.</summary>
        CredmanNachNamensregel,
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Jeder Zugang der Tabelle in jeder Form.</summary>
    public static TheoryData<Zugang, Form> Faelle()
    {
        var faelle = new TheoryData<Zugang, Form>();
        foreach (var eintrag in Zugangstabelle.Alle)
        {
            foreach (var form in Enum.GetValues<Form>())
                faelle.Add(eintrag.Zugang, form);
        }

        return faelle;
    }

    [Theory]
    [MemberData(nameof(Faelle))]
    public async Task Was_der_Leser_anfragt_steht_mit_Namen_und_Quelle_in_der_App_Liste(Zugang zugang, Form form)
    {
        var (text, erwartet) = Verweis(Zugangstabelle.Eintrag(zugang), form);
        var einstellungen = Verweishilfen.MitVerweis(new E { YamtrackAktiv = true }, zugang, text);
        var liste = await GeschriebeneListeAsync(einstellungen);

        // Alle Einträge vorhanden: Der Leser fragt genau die Einträge an, deren Werte er nutzt.
        var tresor = new AufzeichnenderTresor(allesVorhanden: true);
        var vorgaben = Lesen(tresor, einstellungen);

        foreach (var eintrag in Zugangstabelle.Alle)
        {
            var quelle = eintrag.Zugang == zugang ? erwartet : eintrag.Standard;
            var gelesen = vorgaben.Herkunft(eintrag.Zugang);
            Assert.Equal(quelle.TresorName, gelesen);

            var zeile = Assert.Single(liste, c => string.Equals(c.Target, gelesen, StringComparison.Ordinal));
            Assert.Equal((quelle.Mount, quelle.Pfad, quelle.Feld), (zeile.Mount, zeile.Path, zeile.Field));
            Assert.Equal(eintrag.Zweck, zeile.Purpose);

            // Fehlt der Eintrag, nennt der Hinweis denselben Namen und dieselbe Quelle wie die Liste.
            Assert.Equal(
                Zugangstexte.Fehlt(zeile.Target, zeile.QuelleAnzeige),
                Zugangstexte.Fehlt(Zugangstabelle.Verweis(einstellungen, eintrag.Zugang)));
        }

        Assert.All(tresor.Gelesen, name => Assert.Contains(liste, c => string.Equals(c.Target, name, StringComparison.Ordinal)));
    }

    [Theory]
    [MemberData(nameof(Faelle))]
    public async Task Alte_Namen_liest_Cavea_nur_ersatzweise_und_sie_stehen_nicht_in_der_Liste(Zugang zugang, Form form)
    {
        var (text, _) = Verweis(Zugangstabelle.Eintrag(zugang), form);
        var einstellungen = Verweishilfen.MitVerweis(new E { YamtrackAktiv = true }, zugang, text);
        var liste = await GeschriebeneListeAsync(einstellungen);

        // Leerer Tresor: Für Felder auf dem Standard fragt der Leser nach dem neuen Namen auch den alten an.
        var tresor = new AufzeichnenderTresor(allesVorhanden: false);
        Lesen(tresor, einstellungen);

        var ausnahmen = Zugangstabelle.Alle
            .Where(e => Zugangstabelle.Verweis(einstellungen, e.Zugang).Art == VerweisArt.Standard)
            .Select(e => e.AlterName)
            .ToArray();
        var nichtInDerListe = tresor.Gelesen.Where(name => !liste.Any(c => string.Equals(c.Target, name, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(ausnahmen, nichtInDerListe);
        foreach (var eintrag in Zugangstabelle.Alle.Where(e => ausnahmen.Contains(e.AlterName)))
            Assert.True(tresor.Gelesen.IndexOf(eintrag.Standard.TresorName) < tresor.Gelesen.IndexOf(eintrag.AlterName));

        var feldAufStandard = form is Form.Leer or Form.VaultAufStandard or Form.CredmanAufStandard;
        Assert.Equal(feldAufStandard, ausnahmen.Contains(Zugangstabelle.Eintrag(zugang).AlterName));
    }

    [Theory]
    [InlineData("mein/eigener")]
    [InlineData("Apps/server/yamtrack/eigene/TOKEN")]
    [InlineData("apps/CLIENT_ID")]
    [InlineData("apps/data/x/TOKEN")]
    [InlineData("secret/twitch/ID")]
    [InlineData("cavea/twitch/clientid")]
    public async Task Ausnahme_credman_Namen_ausserhalb_der_Namensregel_liest_Cavea_aber_sie_stehen_nicht_in_der_Liste(string name)
    {
        foreach (var eintrag in Zugangstabelle.Alle)
        {
            var einstellungen = Verweishilfen.MitVerweis(new E { YamtrackAktiv = true }, eintrag.Zugang, "credman:" + name);
            var liste = await GeschriebeneListeAsync(einstellungen);
            var tresor = new AufzeichnenderTresor(allesVorhanden: true);

            var vorgaben = Lesen(tresor, einstellungen);

            Assert.Equal(name, vorgaben.Herkunft(eintrag.Zugang));
            Assert.DoesNotContain(liste, c => string.Equals(c.Target, name, StringComparison.OrdinalIgnoreCase));
            Assert.Equal([name], tresor.Gelesen.Where(n => !liste.Any(c => string.Equals(c.Target, n, StringComparison.Ordinal))));
            Assert.Contains("von Hand gepflegt", Zugangstexte.Fehlt(Zugangstabelle.Verweis(einstellungen, eintrag.Zugang)), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Ausnahme_bei_ausgeschaltetem_Yamtrack_fehlen_nur_die_Yamtrack_Eintraege_in_der_Liste()
    {
        var einstellungen = new E { YamtrackAktiv = false };
        var liste = await GeschriebeneListeAsync(einstellungen);
        ZugangsEintrag[] yamtrack = [Zugangstabelle.YamtrackAdresse, Zugangstabelle.YamtrackToken];

        // Alle Einträge vorhanden: Nicht in der Liste stehen genau die neuen Yamtrack-Namen.
        var vorhanden = new AufzeichnenderTresor(allesVorhanden: true);
        var vorgaben = Lesen(vorhanden, einstellungen);
        Assert.Equal(yamtrack.Select(e => e.Standard.TresorName), NichtInDerListe(vorhanden, liste));
        Assert.All(yamtrack, e => Assert.Equal(e.Standard.TresorName, vorgaben.Herkunft(e.Zugang)));

        // Leerer Tresor: dazu die alten Namen als Ersatz, der alte Name der Client-ID wie immer (siehe oben).
        var leer = new AufzeichnenderTresor(allesVorhanden: false);
        Lesen(leer, einstellungen);
        Assert.Equal(
            Zugangstabelle.Alle.SelectMany(e => yamtrack.Contains(e) ? new[] { e.Standard.TresorName, e.AlterName } : [e.AlterName]),
            NichtInDerListe(leer, liste));

        // Die übrigen Anfragen stehen mit Namen und Quelle in der Liste.
        foreach (var eintrag in Zugangstabelle.Alle.Except(yamtrack))
        {
            var zeile = Assert.Single(liste, c => string.Equals(c.Target, vorgaben.Herkunft(eintrag.Zugang), StringComparison.Ordinal));
            Assert.Equal(eintrag.Standard.Anzeige, zeile.QuelleAnzeige);
        }
    }

    [Fact]
    public async Task Das_Update_Token_fragt_der_Updater_unter_dem_Namen_aus_der_App_Liste_an()
    {
        using var ablage = new TestAblage();
        var anmeldedaten = new FalscheAnmeldedaten { Token = "github_pat_abgleich" };
        var netz = new FalschesUpdateNetz();
        var daten = "msi"u8.ToArray();
        var release = Releases.Release("v0.2.1", groesse: daten.Length);
        netz.Antworten(release["assets"]![0]!["url"]!.GetValue<string>(), 200, daten);
        netz.Antworten(
            release["assets"]![1]!["url"]!.GetValue<string>(), 200, Encoding.ASCII.GetBytes($"{Releases.Hex(daten)}  {UpdateQuelle.InstallerName("0.2.1")}\n"));
        netz.Antworten(UpdateQuelle.ReleasesApi, 200, Releases.Liste(release));
        var updater = await Updater.ErzeugenAsync(
            netz, new FakeTimeProvider(new DateTimeOffset(2027, 1, 15, 8, 0, 0, TimeSpan.Zero)), new FalschesUpdateSystem(), anmeldedaten,
            UpdateUmgebung.Standard(ablage.Pfade, "0.2.0"), UpdateKonfiguration.Standard, NullLogger.Instance, _ => { }, _ => { }, Ct);

        // Prüfen und Installieren lesen das Token je für sich.
        await updater.PruefenAsync(Ct);
        await updater.InstallierenAsync("0.2.1", Ct);

        Assert.True(anmeldedaten.Gelesen.Count >= 2);
        var gelesen = Assert.Single(anmeldedaten.Gelesen.Distinct(StringComparer.Ordinal));
        Assert.Equal("latinum/github/releases", gelesen);
        foreach (var yamtrack in new[] { false, true })
        {
            var liste = await GeschriebeneListeAsync(new E { YamtrackAktiv = yamtrack });
            var zeile = Assert.Single(liste, c => string.Equals(c.Target, gelesen, StringComparison.Ordinal));
            Assert.Equal(("apps", "extern/github/latinum-releases-read", "TOKEN"), (zeile.Mount, zeile.Path, zeile.Field));
            Assert.Equal(Zugangstabelle.UpdateTokenQuelle.Anzeige, zeile.QuelleAnzeige);
        }
    }

    /// <summary>Der Text im Zugangsfeld und die Vault-Quelle, aus der Castellan den gelesenen Eintrag füllen muss.</summary>
    private static (string? Text, VaultQuelle Quelle) Verweis(ZugangsEintrag eintrag, Form form)
    {
        var standard = eintrag.Standard;
        var eigenerPfad = VaultQuelle.Erzeugen(standard.Mount, standard.Pfad + "/abgleich", standard.Feld);
        var nachRegel = VaultQuelle.Erzeugen(VaultQuelle.RegelMount, standard.Pfad + "/von-hand", standard.Feld);
        return form switch
        {
            Form.Leer => (null, standard),
            Form.VaultAufStandard => (standard.Verweis, standard),
            Form.CredmanAufStandard => (Zugangsverweis.CredmanPraefix + standard.TresorName, standard),
            Form.VaultEigenerPfad => (eigenerPfad.Verweis, eigenerPfad),
            Form.CredmanNachNamensregel => (Zugangsverweis.CredmanPraefix + nachRegel.TresorName, nachRegel),
            _ => throw new ArgumentOutOfRangeException(nameof(form), form, "Unbekannte Form."),
        };
    }

    /// <summary>Die Anfragen des Lesers, die nicht in der Liste stehen, in ihrer Reihenfolge.</summary>
    private static IEnumerable<string> NichtInDerListe(AufzeichnenderTresor tresor, IReadOnlyList<AppListenEintrag> liste) =>
        tresor.Gelesen.Where(name => !liste.Any(c => string.Equals(c.Target, name, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Liest wie beim Start über die <see cref="ZugangsvorgabenQuelle"/>.</summary>
    private static Zugangsvorgaben Lesen(AufzeichnenderTresor tresor, E einstellungen) =>
        new ZugangsvorgabenQuelle(tresor, NullLogger<ZugangsvorgabenQuelle>.Instance).Laden(einstellungen);

    /// <summary>Die App-Liste, wie sie <see cref="AppListenDienst"/> in die Datei schreibt, zurückgelesen.</summary>
    private static async Task<IReadOnlyList<AppListenEintrag>> GeschriebeneListeAsync(E einstellungen)
    {
        using var ablage = new TestAblage();
        using var dienst = new AppListenDienst(new SpeicherEinstellungen(einstellungen), ablage.Pfade, NullLogger<AppListenDienst>.Instance);
        Assert.True(await dienst.StartenAsync());

        using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(ablage.Pfade.AppListenDatei, Ct));
        var eintraege = json.RootElement.GetProperty("credentials").EnumerateArray()
            .Select(c => new AppListenEintrag(
                c.GetProperty("target").GetString()!,
                c.GetProperty("mount").GetString()!,
                c.GetProperty("path").GetString()!,
                c.GetProperty("field").GetString()!,
                c.GetProperty("purpose").GetString()!))
            .ToArray();
        Assert.Null(AppListe.Pruefen(new AppListe(AppListe.AktuellesFormat, AppListe.CaveaKennung, "Cavea", eintraege)));
        return eintraege;
    }

    /// <summary>Ein Windows-Tresor, der jede Anfrage aufzeichnet und entweder jeden Eintrag hat oder keinen.</summary>
    private sealed class AufzeichnenderTresor(bool allesVorhanden) : IAnmeldedaten
    {
        public List<string> Gelesen { get; } = [];

        public string? Lesen(string ziel)
        {
            Gelesen.Add(ziel);
            return allesVorhanden ? "wert" : null;
        }

        public bool Vorhanden(string ziel) => allesVorhanden;
    }
}
