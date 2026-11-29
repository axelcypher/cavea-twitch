using System.Text;
using System.Text.Json.Nodes;
using Cavea.Core.Einstellungen;
using Cavea.Core.Tests.Ablage;
using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Updates;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;
using E = Cavea.Core.Einstellungen.Einstellungen;

namespace Cavea.Core.Tests.Updates;

/// <summary>Die Zustandsmaschine ohne Netz, nach den Tests von Tesseras Updater.</summary>
public sealed class UpdaterTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2027, 1, 15, 8, 0, 0, TimeSpan.Zero);

    private readonly TestAblage _ablage = new();
    private readonly FalschesUpdateNetz _netz = new();
    private readonly FakeTimeProvider _zeit = new(Start);
    private readonly FalschesUpdateSystem _system = new();
    private readonly FalscheAnmeldedaten _anmeldedaten = new();
    private readonly List<UpdateHinweis> _hinweise = [];
    private readonly Dictionary<string, (string Installer, string Summen)> _adressen = [];

    public void Dispose() => _ablage.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private UpdateUmgebung Umgebung(string aktuell) => UpdateUmgebung.Standard(_ablage.Pfade, aktuell);

    private Task<Updater> UpdaterAsync(string aktuell, UpdateKonfiguration? konfiguration = null) =>
        Updater.ErzeugenAsync(
            _netz, _zeit, _system, _anmeldedaten, Umgebung(aktuell), konfiguration ?? UpdateKonfiguration.Standard,
            NullLogger.Instance, h =>
            {
                lock (_hinweise)
                    _hinweise.Add(h);
            },
            _ => { },
            Ct);

    private List<UpdateHinweis> Hinweise()
    {
        lock (_hinweise)
        {
            var kopie = _hinweise.ToList();
            _hinweise.Clear();
            return kopie;
        }
    }

    /// <summary>Stellt eine Release-Liste bereit, jedes Release mit Installer <paramref name="daten"/> und passender Prüfsummendatei.</summary>
    private void Bereitstellen((string Tag, bool Vorab)[] releases, byte[] daten)
    {
        var liste = new List<JsonObject>();
        foreach (var (tag, vorab) in releases)
        {
            var r = Releases.Release(tag, vorab: vorab, groesse: daten.Length);
            var msi = r["assets"]![0]!["url"]!.GetValue<string>();
            var summen = r["assets"]![1]!["url"]!.GetValue<string>();
            var name = UpdateQuelle.InstallerName(tag.TrimStart('v'));
            _netz.Antworten(msi, 200, daten);
            _netz.Antworten(summen, 200, Encoding.ASCII.GetBytes($"{Releases.Hex(daten)}  {name}\n"));
            _adressen[tag] = (msi, summen);
            liste.Add(r);
        }

        _netz.Antworten(UpdateQuelle.ReleasesApi, 200, Releases.Liste([.. liste]), "\"etag-1\"");
    }

    [Fact]
    public async Task Eine_neue_Version_wird_einmal_angekuendigt()
    {
        Bereitstellen([("v0.2.1", false), ("v0.2.0", false)], "msi"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        Assert.Equal([new UpdateHinweis("0.2.1", true)], Hinweise());
        var s = u.Status;
        Assert.Equal("0.2.1", s.Verfuegbar?.Version);
        Assert.Equal((Start, 1, (string?)null), (s.LetztePruefung, s.Pruefungen, s.LetzterFehler));
        Assert.Equal(Start + TimeSpan.FromHours(6), s.NaechstePruefung);
        // Dieselbe Version bei der nächsten Prüfung: kein zweiter Hinweis.
        await u.PruefenAsync(Ct);
        Assert.Empty(Hinweise());
        // Nach einem Neustart ist der Eintrag ohne Ankündigung wieder da.
        var neu = await UpdaterAsync("0.2.0");
        Assert.Equal([new UpdateHinweis("0.2.1", false)], Hinweise());
        Assert.Equal("0.2.1", neu.Status.Verfuegbar?.Version);
    }

    [Fact]
    public async Task Ohne_neuere_Version_wird_nichts_angeboten()
    {
        Bereitstellen([("v0.2.0", false), ("v0.3.0-rc.1", true)], "msi"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        Assert.Empty(Hinweise());
        Assert.Null(u.Status.Verfuegbar);
        // Nach dem Update wird das vorher gefundene Release nicht mehr angeboten.
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        await u.PruefenAsync(Ct);
        Hinweise();
        var neu = await UpdaterAsync("0.2.1");
        Assert.Empty(Hinweise());
        Assert.Null(neu.Status.Verfuegbar);
    }

    [Fact]
    public async Task Der_Kanal_Vorabversionen_bietet_Vorabversionen_an()
    {
        Bereitstellen([("v0.3.0-rc.1", true), ("v0.2.1", false)], "msi"u8.ToArray());
        var u = await UpdaterAsync("0.2.0", UpdateKonfiguration.Standard with { Kanal = UpdateKanal.Vorabversionen });
        await u.PruefenAsync(Ct);
        Assert.Equal([new UpdateHinweis("0.3.0-rc.1", true)], Hinweise());
        // Zurück zu Releases: Die Vorabversion fällt weg, und die Liste wird sofort neu abgefragt (ohne das ETag des anderen Kanals).
        await u.KonfigurierenAsync(UpdateKonfiguration.Standard, Ct);
        Assert.Equal([new UpdateHinweis(null, false)], Hinweise());
        Assert.Null(u.Status.Verfuegbar);
        Assert.Equal(Start + Pruefplan.Startverzoegerung, u.NaechsteFaelligkeit(Start));
        _zeit.Advance(Pruefplan.Startverzoegerung);
        await u.PruefenAsync(Ct);
        Assert.Equal([new UpdateHinweis("0.2.1", true)], Hinweise());
        Assert.Null(_netz.Anfragen[^1].ETag);
    }

    [Fact]
    public async Task Eine_unveraenderte_Liste_wird_mit_ihrem_ETag_abgefragt()
    {
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        Hinweise();
        _netz.Antworten(UpdateQuelle.ReleasesApi, 304, []);
        _zeit.Advance(TimeSpan.FromHours(7));
        await u.PruefenAsync(Ct);
        Assert.Equal("\"etag-1\"", _netz.Anfragen[^1].ETag);
        Assert.Empty(Hinweise());
        Assert.Equal("0.2.1", u.Status.Verfuegbar?.Version);
        Assert.Equal(Start + TimeSpan.FromHours(7), u.Status.LetztePruefung);
    }

    [Fact]
    public async Task Fehler_werden_nur_protokolliert_und_spaeter_wiederholt()
    {
        _netz.Scheitern(UpdateQuelle.ReleasesApi, "Zeitüberschreitung");
        var u = await UpdaterAsync("0.2.0");
        Assert.Equal(Start + Pruefplan.Startverzoegerung, u.NaechsteFaelligkeit(Start));
        _zeit.Advance(Pruefplan.Startverzoegerung);
        await u.PruefenAsync(Ct);
        Assert.Empty(Hinweise());
        var s = u.Status;
        Assert.Equal("Zeitüberschreitung", s.LetzterFehler);
        Assert.Equal(((DateTimeOffset?)null, 1, UpdateTaetigkeit.Ruht), (s.LetztePruefung, s.Pruefungen, s.Taetigkeit));
        var jetzt = Start + Pruefplan.Startverzoegerung;
        Assert.Equal(jetzt + Pruefplan.ErsteWiederholung, u.NaechsteFaelligkeit(jetzt));
        _netz.Antworten(UpdateQuelle.ReleasesApi, 403, "{}"u8.ToArray());
        await u.PruefenAsync(Ct);
        Assert.Contains("403", u.Status.LetzterFehler, StringComparison.Ordinal);
        Assert.Contains("Limit", u.Status.LetzterFehler, StringComparison.Ordinal);
        _netz.Antworten(UpdateQuelle.ReleasesApi, 429, "{}"u8.ToArray());
        await u.PruefenAsync(Ct);
        Assert.Contains("429", u.Status.LetzterFehler, StringComparison.Ordinal);
        _netz.Antworten(UpdateQuelle.ReleasesApi, 200, "kein json"u8.ToArray());
        await u.PruefenAsync(Ct);
        Assert.Contains("Unerwartete Antwort", u.Status.LetzterFehler, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Automatische_Pruefungen_lassen_sich_abschalten()
    {
        var u = await UpdaterAsync("0.2.0", UpdateKonfiguration.Standard with { Aktiv = false });
        Assert.Null(u.NaechsteFaelligkeit(Start + TimeSpan.FromDays(30)));
        Assert.Null(u.Status.NaechstePruefung);
    }

    [Fact]
    public async Task Ein_bestaetigtes_Update_wird_geprueft_und_installiert()
    {
        Bereitstellen([("v0.2.1", false)], "der Installer"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Empty(_system.Gefragt);
        var (msi, protokoll, daten) = Assert.Single(_system.Installationen);
        Assert.Equal(Path.Combine(_ablage.Pfade.UpdateOrdner, "Cavea-0.2.1-win-x64.msi"), msi);
        Assert.Equal(Path.Combine(_ablage.Pfade.UpdateOrdner, "install-0.2.1.log"), protokoll);
        Assert.Equal("der Installer"u8.ToArray(), daten);
        var s = u.Status;
        Assert.Equal((UpdateTaetigkeit.Ruht, (string?)null, 13L), (s.Taetigkeit, s.InstallFehler, s.Geladen));
    }

    [Fact]
    public async Task Ohne_Bestaetigung_wird_zuerst_gefragt()
    {
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        // „Später“: Nichts wird geladen.
        await u.InstallierenAsync(null, Ct);
        Assert.Equal(["0.2.1"], _system.Gefragt);
        Assert.Empty(_system.Installationen);
        Assert.DoesNotContain(_netz.Anfragen, a => a.Adresse == _adressen["v0.2.1"].Installer || a.Adresse == _adressen["v0.2.1"].Summen);
        _system.Wahl = UpdateWahl.Installieren;
        await u.InstallierenAsync(null, Ct);
        Assert.Single(_system.Installationen);
    }

    [Fact]
    public async Task Eine_Kopie_ohne_Installer_bekommt_die_Release_Seite()
    {
        _system.Installierbar = false;
        _system.Wahl = UpdateWahl.SeiteOeffnen;
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        Assert.False(u.Status.Installierbar);
        await u.InstallierenAsync(null, Ct);
        Assert.Equal([$"{UpdateQuelle.ReleaseSeite}/tag/v0.2.1"], _system.Seiten);
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Contains("nicht per Installer installiert", u.Status.InstallFehler, StringComparison.Ordinal);
        Assert.Empty(_system.Installationen);
    }

    [Fact]
    public async Task Ein_beschaedigter_Download_wird_nicht_installiert()
    {
        Bereitstellen([("v0.2.1", false)], "der Installer"u8.ToArray());
        var (msi, summen) = _adressen["v0.2.1"];
        _netz.Antworten(msi, 200, "der Inst4ller"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Empty(_system.Installationen);
        Assert.Contains("passt nicht zu seiner Prüfsumme", u.Status.InstallFehler, StringComparison.Ordinal);
        // Eine fehlende Prüfsumme und eine abgeschnittene Datei werden ebenso abgelehnt.
        _netz.Antworten(msi, 200, "kurz"u8.ToArray());
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Contains("Bytes statt", u.Status.InstallFehler, StringComparison.Ordinal);
        _netz.Antworten(summen, 200, []);
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Contains("nennt keine Prüfsumme", u.Status.InstallFehler, StringComparison.Ordinal);
        _netz.Antworten(summen, 404, []);
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Contains("SHA256SUMS.txt ließ sich nicht laden", u.Status.InstallFehler, StringComparison.Ordinal);
        Assert.Empty(_system.Installationen);
    }

    [Fact]
    public async Task Exit_Codes_des_Installers_werden_gemeldet()
    {
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        _system.ExitCode = Updater.MsiAbgebrochen;
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Equal("Die Installation wurde abgebrochen.", u.Status.InstallFehler);
        Assert.Equal("0.2.1", u.Status.Verfuegbar?.Version);
        _system.ExitCode = 1603;
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Contains("Code 1603", u.Status.InstallFehler, StringComparison.Ordinal);
        Assert.Contains("install-0.2.1.log", u.Status.InstallFehler, StringComparison.Ordinal);
        _system.ExitCode = Updater.MsiNeustartNoetig;
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Null(u.Status.InstallFehler);
        // Nur der neueste Installer bleibt liegen.
        Assert.Single(Directory.GetFiles(_ablage.Pfade.UpdateOrdner));
    }

    [Fact]
    public async Task Eine_nicht_angebotene_Version_wird_abgelehnt()
    {
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Equal("Kein Update verfügbar.", u.Status.InstallFehler);
        await u.PruefenAsync(Ct);
        await u.InstallierenAsync("0.9.0", Ct);
        Assert.Contains("nicht angeboten", u.Status.InstallFehler, StringComparison.Ordinal);
        Assert.Empty(_system.Installationen);
    }

    [Fact]
    public async Task Nach_dem_Update_bietet_ein_304_nichts_an()
    {
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        Hinweise();
        _netz.Antworten(UpdateQuelle.ReleasesApi, 304, [], "\"etag-1\"");
        var neu = await UpdaterAsync("0.2.1");
        Assert.Empty(Hinweise());
        await neu.PruefenAsync(Ct);
        Assert.Equal(((UpdateRelease?)null, (string?)null), (neu.Status.Verfuegbar, neu.Status.LetzterFehler));
        Assert.Equal("\"etag-1\"", _netz.Anfragen[^1].ETag);
    }

    /// <summary>
    /// <c>update.json</c> liegt im Datenordner des Nutzers, den jedes Programm des Nutzers schreiben kann. Ein Release,
    /// das <see cref="ReleaseAuswahl.Waehlen"/> so nicht geliefert hätte, wird verworfen: keine fremde Adresse, kein Pfad.
    /// </summary>
    [Fact]
    public async Task Ein_gemerktes_Release_wird_erneut_geprueft()
    {
        var daten = "nicht der echte Installer"u8.ToArray();
        _netz.Antworten("https://boese.example/x.msi", 200, daten);
        _netz.Antworten("https://boese.example/summen", 200, Encoding.ASCII.GetBytes($"{Releases.Hex(daten)}  ..\\boese.msi\n"));
        var zustand = new JsonObject
        {
            ["Version"] = Updater.ZustandVersion,
            ["Release"] = new JsonObject
            {
                ["Version"] = "9.9.9",
                ["Tag"] = "v9.9.9",
                ["Name"] = "Cavea 9.9.9",
                ["Seite"] = "C:\\Windows\\System32\\calc.exe",
                ["Installer"] = "..\\boese.msi",
                ["InstallerAdresse"] = "https://boese.example/x.msi",
                ["InstallerGroesse"] = daten.Length,
                ["PruefsummenAdresse"] = "https://boese.example/summen",
            },
        };
        Directory.CreateDirectory(_ablage.Pfade.LokalerOrdner);
        await File.WriteAllTextAsync(_ablage.Pfade.UpdateZustandsDatei, zustand.ToJsonString(), Ct);
        var u = await UpdaterAsync("0.2.0");
        Assert.Empty(Hinweise());
        await u.InstallierenAsync("9.9.9", Ct);
        Assert.Empty(_netz.Anfragen);
        Assert.Empty(_system.Installationen);
        Assert.Equal("Kein Update verfügbar.", u.Status.InstallFehler);
    }

    /// <summary>Ein gemerktes echtes Release übersteht den Neustart samt Notizen und Asset-Adressen.</summary>
    [Fact]
    public async Task Ein_gemerktes_echtes_Release_wird_wieder_installierbar()
    {
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        var json = await File.ReadAllTextAsync(_ablage.Pfade.UpdateZustandsDatei, Ct);
        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
        var neu = await UpdaterAsync("0.2.0");
        Assert.Equal(u.Status.Verfuegbar, neu.Status.Verfuegbar);
        await neu.InstallierenAsync("0.2.1", Ct);
        Assert.Single(_system.Installationen);
    }

    [Fact]
    public async Task Installationsanfragen_werden_gezaehlt()
    {
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Equal(1, u.Status.Installationen);
        await u.PruefenAsync(Ct);
        _system.ExitCode = Updater.MsiAbgebrochen;
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Equal((2, "Die Installation wurde abgebrochen."), (u.Status.Installationen, u.Status.InstallFehler));
        _system.ExitCode = 0;
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Equal((3, (string?)null), (u.Status.Installationen, u.Status.InstallFehler));
    }

    [Fact]
    public async Task Ohne_Token_erklaert_ein_404_das_private_Repository()
    {
        _netz.Antworten(UpdateQuelle.ReleasesApi, 404, "{\"message\":\"Not Found\"}"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        Assert.Equal(
            "Das Repository ist privat (Status 404). Eintrag „latinum/github/releases“ fehlt im Windows-Tresor. Castellan legt ihn aus Vault an (apps/extern/github/latinum-releases-read#TOKEN); ohne Castellan unter Einstellungen › Zugangsdaten von Hand speichern.",
            u.Status.LetzterFehler);
        Assert.False(u.Status.TokenGenutzt);
        Assert.Null(_netz.Anfragen[^1].Token);
    }

    [Fact]
    public async Task Mit_Token_wird_es_bei_jeder_Pruefung_neu_gelesen_und_mitgeschickt()
    {
        _netz.Antworten(UpdateQuelle.ReleasesApi, 404, "{}"u8.ToArray());
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        Assert.False(u.Status.TokenGenutzt);

        // Nachgetragen ohne Neustart.
        _anmeldedaten.Token = "github_pat_geheim";
        await u.PruefenAsync(Ct);
        Assert.True(u.Status.TokenGenutzt);
        Assert.Equal("github_pat_geheim", _netz.Anfragen[^1].Token);
        Assert.Equal($"Token hat keinen Zugriff auf {UpdateQuelle.Repository} (Status 404).", u.Status.LetzterFehler);
        _netz.Antworten(UpdateQuelle.ReleasesApi, 401, "{}"u8.ToArray());
        await u.PruefenAsync(Ct);
        Assert.StartsWith("Token ungültig oder abgelaufen", u.Status.LetzterFehler, StringComparison.Ordinal);
        Assert.DoesNotContain("geheim", u.Status.LetzterFehler, StringComparison.Ordinal);

        // Das Token steht weder im Zustand noch in der Anfrage als Text.
        Assert.DoesNotContain("geheim", _netz.Anfragen[^1].ToString(), StringComparison.Ordinal);
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        await u.PruefenAsync(Ct);
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.All(_netz.Anfragen.Skip(3), a => Assert.Equal("github_pat_geheim", a.Token));
        Assert.DoesNotContain("geheim", await File.ReadAllTextAsync(_ablage.Pfade.UpdateZustandsDatei, Ct), StringComparison.Ordinal);
        Assert.Contains(UpdateQuelle.TokenZiel, _anmeldedaten.Gelesen);
    }

    /// <summary>Darf so nicht installiert werden (etwa mit Administratorrechten), ist das ein Fehler, kein Ausweichen.</summary>
    [Fact]
    public async Task Das_System_waehlt_den_Ordner()
    {
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        var anderer = Path.Combine(_ablage.Wurzel, "anderer");
        _system.OrdnerWahl = _ => anderer;
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Equal(Path.Combine(anderer, "Cavea-0.2.1-win-x64.msi"), Assert.Single(_system.Installationen).Msi);
        _system.OrdnerWahl = _ => throw new UpdateFehler("nicht erlaubt");
        await u.InstallierenAsync("0.2.1", Ct);
        Assert.Equal("nicht erlaubt", u.Status.InstallFehler);
        Assert.Single(_system.Installationen);
    }

    [Fact]
    public async Task Der_Dienst_prueft_Anfragen_bevor_er_sie_einreiht()
    {
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        await using var dienst = Dienst();
        dienst.Starten();
        await Warten.BisAsync(() => dienst.Status.Aktuell == "0.2.0", "Start");
        Assert.Contains("Kein Update verfügbar", Assert.Throws<UpdateFehler>(() => dienst.Installieren("0.2.1")).Message, StringComparison.Ordinal);
        Assert.Throws<UpdateFehler>(dienst.Fragen);
        dienst.Pruefen();
        await Warten.BisAsync(() => dienst.Status is { Pruefungen: 1, Taetigkeit: UpdateTaetigkeit.Ruht }, "Prüfung");
        Assert.Contains("nicht angeboten", Assert.Throws<UpdateFehler>(() => dienst.Installieren("0.3.0")).Message, StringComparison.Ordinal);
        Assert.Contains("geladen", dienst.Installieren("0.2.1"), StringComparison.Ordinal);
        await Warten.BisAsync(() => _system.AnzahlInstallationen == 1, "Installation");
    }

    /// <summary>Zwei schnelle Bestätigungen (Doppelklick) installieren einmal.</summary>
    [Fact]
    public async Task Zwei_schnelle_Bestaetigungen_installieren_einmal()
    {
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        _system.ExitCode = Updater.MsiAbgebrochen;
        await using var dienst = Dienst();
        dienst.Starten();
        dienst.Pruefen();
        await Warten.BisAsync(() => dienst.Status is { Pruefungen: 1, Taetigkeit: UpdateTaetigkeit.Ruht }, "Prüfung");
        dienst.Installieren("0.2.1");
        var zweite = Record.Exception(() => dienst.Installieren("0.2.1"));
        var pruefung = Record.Exception(dienst.Pruefen);
        if (zweite is not null)
            Assert.Contains("gerade installiert", Assert.IsType<UpdateFehler>(zweite).Message, StringComparison.Ordinal);
        if (pruefung is not null)
            Assert.Contains("gerade installiert", Assert.IsType<UpdateFehler>(pruefung).Message, StringComparison.Ordinal);

        // Angenommen wird die zweite nur, wenn die erste schon fertig war; dann läuft der Installer ein zweites Mal.
        var erwartet = zweite is null ? 2 : 1;
        await Warten.BisAsync(() => dienst.Status is { Taetigkeit: UpdateTaetigkeit.Ruht } s && s.Installationen >= erwartet, "Installation");
        Assert.Equal(erwartet, _system.AnzahlInstallationen);
    }

    [Fact]
    public async Task Der_Dienst_uebernimmt_geaenderte_Einstellungen()
    {
        Bereitstellen([("v0.3.0-rc.1", true), ("v0.2.1", false)], "msi"u8.ToArray());
        var einstellungen = Substitute.For<IEinstellungen>();
        einstellungen.Aktuell.Returns(new E { UpdatesAktiv = false });
        await using var dienst = Dienst(einstellungen);
        dienst.Starten();
        dienst.Pruefen();
        await Warten.BisAsync(() => dienst.Status is { Pruefungen: 1, Taetigkeit: UpdateTaetigkeit.Ruht }, "Prüfung");
        Assert.Equal("0.2.1", dienst.Status.Verfuegbar?.Version);
        Assert.False(dienst.Status.Aktiv);

        einstellungen.Aktuell.Returns(new E { UpdatesAktiv = true, UpdateKanal = UpdateKanal.Vorabversionen });
        einstellungen.Geaendert += Raise.Event();
        await Warten.BisAsync(() => dienst.Status is { Aktiv: true, Kanal: UpdateKanal.Vorabversionen }, "Einstellungen");
        Assert.Equal(Start + Pruefplan.Startverzoegerung, dienst.Status.NaechstePruefung);
    }

    /// <summary>Code-Review: Ein unerwarteter Fehler beim Prüfen zählt als Fehlschlag und lässt den Updater ruhen.</summary>
    [Fact]
    public async Task Ein_unerwarteter_Fehler_beim_Pruefen_zaehlt_als_Fehlschlag()
    {
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        _anmeldedaten.Fehler = new InvalidOperationException("Win32-Fehler 1312");
        var u = await UpdaterAsync("0.2.0");
        await u.PruefenAsync(Ct);
        Assert.Equal(UpdateTaetigkeit.Ruht, u.Status.Taetigkeit);
        Assert.Contains("Unerwarteter Fehler (InvalidOperationException)", u.Status.LetzterFehler, StringComparison.Ordinal);
        Assert.Equal(1, u.Status.Pruefungen);
        Assert.True(u.NaechsteFaelligkeit(_zeit.GetUtcNow()) > _zeit.GetUtcNow(), "die nächste Prüfung wartet");
    }

    /// <summary>Code-Review: Wirft der Bestätigungsdialog, bleibt die Schleife am Leben und der Fehler sichtbar.</summary>
    [Fact]
    public async Task Ein_Fehler_im_Bestaetigungsdialog_beendet_den_Updater_nicht()
    {
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        _system.BestaetigenFehler = new InvalidOperationException("Fenster geschlossen");
        await using var dienst = Dienst();
        dienst.Starten();
        dienst.Pruefen();
        await Warten.BisAsync(() => dienst.Status is { Pruefungen: 1, Taetigkeit: UpdateTaetigkeit.Ruht }, "Prüfung");
        dienst.Fragen();
        await Warten.BisAsync(() => dienst.Status is { Installationen: 1, Taetigkeit: UpdateTaetigkeit.Ruht }, "Rückfrage");
        Assert.Contains("Unerwarteter Fehler", dienst.Status.InstallFehler, StringComparison.Ordinal);

        _system.BestaetigenFehler = null;
        dienst.Pruefen();
        await Warten.BisAsync(() => dienst.Status is { Pruefungen: 2, Taetigkeit: UpdateTaetigkeit.Ruht }, "zweite Prüfung");
    }

    /// <summary>Code-Review: Mehrere Klicks auf „Jetzt prüfen“ während einer Prüfung fragen GitHub nicht mehrmals.</summary>
    [Fact]
    public async Task Mehrere_Klicks_auf_Jetzt_pruefen_fragen_einmal()
    {
        Bereitstellen([("v0.2.1", false)], "msi"u8.ToArray());
        await using var dienst = Dienst();
        for (var i = 0; i < 5; i++)
            dienst.Pruefen();
        dienst.Starten();
        await Warten.BisAsync(() => dienst.Status is { Pruefungen: 1, Taetigkeit: UpdateTaetigkeit.Ruht }, "Prüfung");
        await Task.Delay(100, Ct);
        Assert.Equal(1, dienst.Status.Pruefungen);
        Assert.Single(_netz.Anfragen, a => a.Adresse == UpdateQuelle.ReleasesApi);
    }

    private UpdateDienst Dienst(IEinstellungen? einstellungen = null)
    {
        if (einstellungen is null)
        {
            einstellungen = Substitute.For<IEinstellungen>();
            einstellungen.Aktuell.Returns(new E { UpdatesAktiv = false });
        }

        return new UpdateDienst(_netz, _zeit, _system, _anmeldedaten, einstellungen, Umgebung("0.2.0"), NullLogger<UpdateDienst>.Instance);
    }

    [Fact]
    public void Die_Einstellungen_werden_beschnitten()
    {
        var e = new E();
        Assert.Equal((true, UpdateKanal.Stabil, 6), (e.UpdatesAktiv, e.UpdateKanal, e.UpdateIntervallStunden));
        var falsch = EinstellungsRegeln.Begrenzen(e with { UpdateIntervallStunden = 0, UpdateKanal = (UpdateKanal)9 });
        Assert.Equal((UpdateKanal.Stabil, 1), (falsch.UpdateKanal, falsch.UpdateIntervallStunden));
        Assert.Equal(720, EinstellungsRegeln.Begrenzen(e with { UpdateIntervallStunden = 10_000 }).UpdateIntervallStunden);
    }
}
