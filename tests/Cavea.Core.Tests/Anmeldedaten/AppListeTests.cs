using System.Text;
using System.Text.Json;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Tests.Ablage;
using Cavea.Core.Tests.Yamtrack;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using E = Cavea.Core.Einstellungen.Einstellungen;

namespace Cavea.Core.Tests.Anmeldedaten;

public sealed class AppListeTests : IDisposable
{
    private readonly TestAblage _ablage = new();

    public void Dispose() => _ablage.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Ohne_Yamtrack_stehen_nur_Client_ID_und_Update_Token_in_der_Liste()
    {
        var liste = AppListe.FuerCavea(new E());

        Assert.Equal((1, "cavea", "Cavea"), (liste.Format, liste.App, liste.DisplayName));
        Assert.Equal(
            [
                new AppListenEintrag("apps/windows/cavea/oauth/CLIENT_ID", "apps", "windows/cavea/oauth", "CLIENT_ID", "Twitch-Anwendung: Client-ID"),
                new AppListenEintrag("latinum/github/releases", "apps", "extern/github/latinum-releases-read", "TOKEN", "Updates: GitHub-Token für die Releases"),
            ],
            liste.Credentials);
        Assert.Null(AppListe.Pruefen(liste));
    }

    [Fact]
    public void Mit_Yamtrack_kommen_Adresse_und_Token_dazu_sortiert_nach_Target()
    {
        var liste = AppListe.FuerCavea(new E { YamtrackAktiv = true });

        Assert.Equal(
            ["apps/server/yamtrack/api-cavea/TOKEN", "apps/server/yamtrack/api-cavea/URL", "apps/windows/cavea/oauth/CLIENT_ID", "latinum/github/releases"],
            liste.Credentials.Select(c => c.Target));
        Assert.Null(AppListe.Pruefen(liste));
    }

    [Fact]
    public void Eigene_Pfade_ersetzen_den_Standard_credman_fehlt_in_der_Liste()
    {
        var liste = AppListe.FuerCavea(new E
        {
            YamtrackAktiv = true,
            TwitchClientIdVerweis = "vault:secret/twitch#ID",
            YamtrackAdresseVerweis = "credman:meine/adresse",
            YamtrackTokenVerweis = "vault:apps/server/yamtrack/api-cavea#TOKEN",
        });

        Assert.Equal(["apps/server/yamtrack/api-cavea/TOKEN", "latinum/github/releases", "secret/twitch/ID"], liste.Credentials.Select(c => c.Target));
        var eigene = liste.Credentials.Single(c => c.Target == "secret/twitch/ID");
        Assert.Equal(("secret", "twitch", "ID", "secret/twitch#ID"), (eigene.Mount, eigene.Path, eigene.Field, eigene.QuelleAnzeige));
    }

    [Fact]
    public void Ein_credman_Name_nach_der_Namensregel_steht_mit_Quelle_in_der_Liste()
    {
        var liste = AppListe.FuerCavea(new E
        {
            YamtrackAktiv = true,
            TwitchClientIdVerweis = "credman:apps/windows/cavea/oauth/CLIENT_ID",
            YamtrackTokenVerweis = "credman:apps/server/yamtrack/zweite/TOKEN",
        });

        Assert.Equal(
            ["apps/server/yamtrack/api-cavea/URL", "apps/server/yamtrack/zweite/TOKEN", "apps/windows/cavea/oauth/CLIENT_ID", "latinum/github/releases"],
            liste.Credentials.Select(c => c.Target));
        var eigene = liste.Credentials.Single(c => c.Target == "apps/server/yamtrack/zweite/TOKEN");
        Assert.Equal(("apps", "server/yamtrack/zweite", "TOKEN", "Yamtrack: API-Token"), (eigene.Mount, eigene.Path, eigene.Field, eigene.Purpose));
        Assert.Null(AppListe.Pruefen(liste));
    }

    [Fact]
    public void Zeigen_zwei_Felder_auf_dasselbe_Vault_Feld_steht_es_nur_einmal_in_der_Liste()
    {
        var liste = AppListe.FuerCavea(new E
        {
            YamtrackAktiv = true,
            YamtrackAdresseVerweis = "vault:apps/server/yamtrack/api-cavea#token",
            YamtrackTokenVerweis = "vault:apps/server/yamtrack/api-cavea#TOKEN",
        });

        Assert.Single(liste.Credentials, c => c.Target.Equals("apps/server/yamtrack/api-cavea/TOKEN", StringComparison.OrdinalIgnoreCase));
        Assert.Null(AppListe.Pruefen(liste));
    }

    [Fact]
    public void Serialisieren_schreibt_UTF8_ohne_BOM_mit_den_Feldnamen_der_Spezifikation()
    {
        var bytes = AppListe.Serialisieren(AppListe.FuerCavea(new E { YamtrackAktiv = true }));

        Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        Assert.Contains("„", Encoding.UTF8.GetString(AppListe.Serialisieren(Liste(Eintrag("apps/a/F") with { Purpose = "Proxmox „cluster“" }))), StringComparison.Ordinal);
        using var json = JsonDocument.Parse(bytes);
        var wurzel = json.RootElement;
        Assert.Equal(["format", "app", "displayName", "credentials"], wurzel.EnumerateObject().Select(p => p.Name));
        Assert.Equal(1, wurzel.GetProperty("format").GetInt32());
        Assert.Equal("cavea", wurzel.GetProperty("app").GetString());
        var erster = wurzel.GetProperty("credentials")[0];
        Assert.Equal(["target", "mount", "path", "field", "purpose"], erster.EnumerateObject().Select(p => p.Name));
        Assert.Equal("apps/server/yamtrack/api-cavea/TOKEN", erster.GetProperty("target").GetString());
        Assert.Equal("server/yamtrack/api-cavea", erster.GetProperty("path").GetString());
    }

    [Fact]
    public void Pruefen_haelt_die_Grenzen_der_Spezifikation_ein()
    {
        Assert.Null(AppListe.Pruefen(Liste(Enumerable.Range(0, 128).Select(i => Eintrag($"apps/p/F{i:D3}")).ToArray())));
        Assert.NotNull(AppListe.Pruefen(Liste(Enumerable.Range(0, 129).Select(i => Eintrag($"apps/p/F{i:D3}")).ToArray())));

        Assert.NotNull(AppListe.Pruefen(Liste() with { Format = 2 }));
        Assert.NotNull(AppListe.Pruefen(Liste() with { App = "Cavea" }));
        Assert.NotNull(AppListe.Pruefen(Liste() with { App = "1cavea" }));
        Assert.NotNull(AppListe.Pruefen(Liste() with { App = "a" + new string('b', 32) }));
        Assert.Null(AppListe.Pruefen(Liste() with { App = "a" + new string('b', 31) }));
        Assert.NotNull(AppListe.Pruefen(Liste() with { DisplayName = new string('x', 41) }));
        Assert.Null(AppListe.Pruefen(Liste() with { DisplayName = new string('x', 40) }));
        Assert.NotNull(AppListe.Pruefen(Liste() with { DisplayName = " " }));

        Assert.NotNull(AppListe.Pruefen(Liste(Eintrag("apps/a/F"), Eintrag("APPS/A/f") with { Mount = "APPS", Path = "A", Field = "f" })));
        Assert.NotNull(AppListe.Pruefen(Liste(Eintrag("apps/a/F") with { Target = "apps/a/G" })));
        Assert.NotNull(AppListe.Pruefen(Liste(Eintrag("apps/a/F") with { Purpose = new string('z', 201) })));
        Assert.Null(AppListe.Pruefen(Liste(Eintrag("apps/a/F") with { Purpose = new string('z', 200) })));
        Assert.NotNull(AppListe.Pruefen(Liste(Eintrag("apps/data/x/F") with { Path = "data/x" })));
    }

    [Fact]
    public void Das_Update_Token_ist_die_einzige_Ausnahme_der_Namensregel()
    {
        var update = new AppListenEintrag("latinum/github/releases", "apps", "extern/github/latinum-releases-read", "TOKEN", "Update");
        Assert.Null(AppListe.Pruefen(Liste(update)));
        Assert.NotNull(AppListe.Pruefen(Liste(update with { Path = "extern/github/anderes" })));
        Assert.NotNull(AppListe.Pruefen(Liste(update with { Target = "latinum/github/anderes" })));
    }

    [Fact]
    public async Task Der_Dienst_schreibt_die_Liste_beim_Start_und_nur_bei_geaendertem_Inhalt()
    {
        var einstellungen = new SpeicherEinstellungen(new E());
        using var dienst = new AppListenDienst(einstellungen, _ablage.Pfade, NullLogger<AppListenDienst>.Instance);
        var datei = _ablage.Pfade.AppListenDatei;
        Assert.Equal(Path.Combine(_ablage.Pfade.LokalerOrdner, "credentials", "cavea.json"), datei);

        Assert.True(await dienst.StartenAsync());
        Assert.Equal(AppListe.Serialisieren(AppListe.FuerCavea(new E())), await File.ReadAllBytesAsync(datei, Ct));
        var geschrieben = File.GetLastWriteTimeUtc(datei);

        Assert.False(await dienst.AbgleichenAsync());
        await einstellungen.AendernAsync(e => e with { Lautstaerke = 10 }, Ct);
        Assert.False(await dienst.AbgleichenAsync());
        Assert.Equal(geschrieben, File.GetLastWriteTimeUtc(datei));

        // Yamtrack einschalten ändert die Menge: Die Änderung der Einstellungen allein löst das Schreiben aus.
        await einstellungen.AendernAsync(e => e with { YamtrackAktiv = true }, Ct);
        await WartenAsync(() => File.ReadAllText(datei).Contains("api-cavea/TOKEN", StringComparison.Ordinal));
        Assert.Equal(["cavea.json"], Directory.GetFiles(_ablage.Pfade.AppListenOrdner).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Nebenlaeufige_Aenderungen_enden_beim_letzten_Stand()
    {
        // Übernommen aus dem Review (Versuch 1): viele Änderungen aus mehreren Threads, am Ende der letzte Stand, keine Reste.
        var einstellungen = new SpeicherEinstellungen(new E());
        using var dienst = new AppListenDienst(einstellungen, _ablage.Pfade, NullLogger<AppListenDienst>.Instance);
        await dienst.StartenAsync();

        await Task.WhenAll(Enumerable.Range(0, 50).Select(i => Task.Run(
            () => einstellungen.AendernAsync(e => e with { YamtrackAktiv = i % 2 == 0 }, Ct), Ct)));
        await einstellungen.AendernAsync(e => e with { YamtrackAktiv = true, TwitchClientIdVerweis = "vault:secret/x#ID" }, Ct);
        await dienst.AbgleichenAsync();

        Assert.Equal(AppListe.Serialisieren(AppListe.FuerCavea(einstellungen.Aktuell)), await File.ReadAllBytesAsync(_ablage.Pfade.AppListenDatei, Ct));
        Assert.Equal(["cavea.json"], Directory.GetFiles(_ablage.Pfade.AppListenOrdner).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Eine_von_aussen_veraenderte_Datei_wird_beim_naechsten_Abgleich_ersetzt()
    {
        var einstellungen = new SpeicherEinstellungen(new E());
        using var dienst = new AppListenDienst(einstellungen, _ablage.Pfade, NullLogger<AppListenDienst>.Instance);
        Directory.CreateDirectory(_ablage.Pfade.AppListenOrdner);
        await File.WriteAllTextAsync(_ablage.Pfade.AppListenDatei, "{}", Ct);

        Assert.True(await dienst.AbgleichenAsync());
        Assert.Equal(AppListe.Serialisieren(AppListe.FuerCavea(new E())), await File.ReadAllBytesAsync(_ablage.Pfade.AppListenDatei, Ct));
    }

    [Fact]
    public async Task Fehler_beim_Schreiben_werden_nur_protokolliert()
    {
        // Wo der Ordner hin soll, liegt eine Datei: Anlegen scheitert, der Dienst wirft trotzdem nicht.
        Directory.CreateDirectory(_ablage.Pfade.LokalerOrdner);
        await File.WriteAllTextAsync(_ablage.Pfade.AppListenOrdner, "keine Ordner", Ct);
        using var dienst = new AppListenDienst(new SpeicherEinstellungen(new E()), _ablage.Pfade, NullLogger<AppListenDienst>.Instance);

        Assert.False(await dienst.StartenAsync());
    }

    [Fact]
    public async Task Auch_unerwartete_Fehler_landen_nur_im_Log()
    {
        var einstellungen = Substitute.For<Core.Einstellungen.IEinstellungen>();
        einstellungen.Aktuell.Returns(_ => throw new InvalidOperationException("kaputt"));
        var logger = new ZaehlenderLogger();
        using var dienst = new AppListenDienst(einstellungen, _ablage.Pfade, logger);

        Assert.False(await dienst.StartenAsync());
        Assert.False(await dienst.AbgleichenAsync());
        Assert.Equal(2, logger.Fehler);
    }

    [Fact]
    public async Task Nach_der_Freigabe_folgt_der_Dienst_den_Einstellungen_nicht_mehr()
    {
        var einstellungen = new SpeicherEinstellungen(new E());
        var dienst = new AppListenDienst(einstellungen, _ablage.Pfade, NullLogger<AppListenDienst>.Instance);
        await dienst.StartenAsync();
        dienst.Dispose();

        await einstellungen.AendernAsync(e => e with { YamtrackAktiv = true }, Ct);
        await Task.Delay(100, Ct);

        Assert.DoesNotContain("yamtrack", await File.ReadAllTextAsync(_ablage.Pfade.AppListenDatei, Ct), StringComparison.Ordinal);
    }

    private static AppListenEintrag Eintrag(string target)
    {
        var teile = target.Split('/');
        return new AppListenEintrag(target, teile[0], string.Join('/', teile[1..^1]), teile[^1], "Zweck");
    }

    private static AppListe Liste(params AppListenEintrag[] eintraege) => new(1, "cavea", "Cavea", eintraege);

    private static async Task WartenAsync(Func<bool> bedingung)
    {
        bool Erfuellt()
        {
            try
            {
                return bedingung();
            }
            catch (IOException)
            {
                return false;
            }
        }

        for (var i = 0; i < 200 && !Erfuellt(); i++)
            await Task.Delay(25, Ct);
        Assert.True(Erfuellt());
    }
}

/// <summary>Zählt Einträge der Stufe Error.</summary>
internal sealed class ZaehlenderLogger : ILogger<AppListenDienst>
{
    public int Fehler;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (logLevel == LogLevel.Error)
            Interlocked.Increment(ref Fehler);
    }
}
