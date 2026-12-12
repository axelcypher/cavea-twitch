using System.Text;
using Cavea.Core.Einstellungen;
using Cavea.Core.Updates;
using Xunit;

namespace Cavea.Core.Tests.Updates;

public sealed class ReleaseAuswahlTests
{
    private static SemVer V(string text) => SemVer.Lesen(text) ?? throw new FormatException(text);

    private static string? Waehlen(UpdateKanal kanal, string aktuell, params System.Text.Json.Nodes.JsonObject[] releases) =>
        ReleaseAuswahl.Waehlen(Releases.Liste(releases), kanal, V(aktuell))?.Version;

    [Fact]
    public void Versionen_werden_gelesen_und_ausgegeben()
    {
        var v = V("1.2.3");
        Assert.Equal((1UL, 2UL, 3UL), (v.Major, v.Minor, v.Patch));
        Assert.Empty(v.Vorab);
        Assert.Equal("0.2.0-rc.1", V("v0.2.0-rc.1").ToString());
        Assert.Equal("1.0.0", V("1.0.0+build.5").ToString());
        foreach (var falsch in new[] { "", "1", "1.2", "1.2.3.4", "01.2.3", "1.2.x", "1.2.3-", "1.2.3-a..b", "-1.2.3", "1.2.3-ä" })
            Assert.Null(SemVer.Lesen(falsch));
    }

    [Fact]
    public void Versionen_folgen_der_Rangfolge_von_SemVer()
    {
        string[] reihe =
        [
            "0.1.0", "0.1.1", "0.2.0-alpha", "0.2.0-alpha.1", "0.2.0-alpha.beta", "0.2.0-beta", "0.2.0-beta.2", "0.2.0-beta.11",
            "0.2.0-rc.1", "0.2.0", "0.10.0", "1.0.0",
        ];
        for (var i = 1; i < reihe.Length; i++)
            Assert.True(V(reihe[i - 1]) < V(reihe[i]), $"{reihe[i - 1]} < {reihe[i]}");
        Assert.Equal(0, V("1.0.0+a").CompareTo(V("1.0.0+b")));
    }

    [Fact]
    public void Das_neueste_Release_des_Kanals_wird_angeboten()
    {
        System.Text.Json.Nodes.JsonObject[] liste =
        [
            Releases.Release("v0.3.0-rc.1", vorab: true),
            Releases.Release("v0.2.1"),
            Releases.Release("v0.2.0"),
            Releases.Release("v0.4.0", entwurf: true),
            Releases.Release("v0.3.5", dateien: false),
            Releases.Release("nightly", vorab: true),
            Releases.Release("v0.3.1-beta"),
        ];
        Assert.Equal("0.2.1", Waehlen(UpdateKanal.Stabil, "0.2.0", liste));
        Assert.Equal("0.3.1-beta", Waehlen(UpdateKanal.Vorabversionen, "0.2.0", liste));
        Assert.Null(Waehlen(UpdateKanal.Stabil, "0.2.1", liste));
        Assert.Null(Waehlen(UpdateKanal.Stabil, "0.9.0", liste));
        // Das Release einer laufenden Vorabversion ist neuer.
        Assert.Equal("0.3.0", Waehlen(UpdateKanal.Stabil, "0.3.0-rc.1", Releases.Release("v0.3.0")));
    }

    [Fact]
    public void Ein_Testbuild_bekommt_das_Release_derselben_Version_nicht_angeboten()
    {
        // Testbuilds tragen die Version des letzten Releases; die Buildnummer zählt für den Updater nicht (docs/releasing.md).
        Assert.Null(Waehlen(UpdateKanal.Stabil, "0.6.0", Releases.Release("v0.6.0")));
        Assert.Null(Waehlen(UpdateKanal.Vorabversionen, "0.6.0+712", Releases.Release("v0.6.0")));
        Assert.Equal("0.6.1", Waehlen(UpdateKanal.Stabil, "0.6.0+712", Releases.Release("v0.6.1"), Releases.Release("v0.6.0")));
    }

    [Fact]
    public void Fremde_Adressen_werden_nicht_angenommen()
    {
        var fremdeDownload = Releases.Release("v0.2.1");
        fremdeDownload["assets"]![0]!["browser_download_url"] = "https://example.com/Cavea-0.2.1-win-x64.msi";
        Assert.Null(Waehlen(UpdateKanal.Stabil, "0.2.0", fremdeDownload));

        var fremdeApi = Releases.Release("v0.2.1");
        fremdeApi["assets"]![0]!["url"] = "https://api.github.com/repos/jemand/anders/releases/assets/5";
        Assert.Null(Waehlen(UpdateKanal.Stabil, "0.2.1-rc.1", fremdeApi));

        // Ein Asset eines anderen Tags zählt nicht für dieses Release.
        var andererTag = Releases.Release("v0.2.1");
        andererTag["assets"]![0]!["browser_download_url"] = UpdateQuelle.DownloadAdresse("v0.1.0", "Cavea-0.2.1-win-x64.msi");
        Assert.Null(Waehlen(UpdateKanal.Stabil, "0.2.0", andererTag));
    }

    [Fact]
    public void Nur_echte_Releases_werden_verwendet()
    {
        var info = ReleaseAuswahl.Waehlen(Releases.Liste(Releases.Release("v0.2.1")), UpdateKanal.Stabil, V("0.2.0"));
        Assert.NotNull(info);
        Assert.True(info.IstEcht());
        Func<UpdateRelease, UpdateRelease>[] falsch =
        [
            r => r with { Installer = "..\\boese.msi" },
            r => r with { InstallerAdresse = "https://boese.example/Cavea-0.2.1-win-x64.msi" },
            r => r with { InstallerAdresse = UpdateQuelle.AssetApiPraefix + "12/../../x" },
            r => r with { PruefsummenAdresse = UpdateQuelle.DownloadAdresse("v9.9.9", UpdateQuelle.Pruefsummendatei) },
            r => r with { PruefsummenAdresse = r.InstallerAdresse },
            r => r with { Tag = "v0.2.2" },
            r => r with { Version = "0.2.1+x" },
            r => r with { Seite = "file:///C:/Windows/System32/cmd.exe" },
            r => r with { Seite = $"{UpdateQuelle.ReleaseSeitePraefix}tag/v0.2.1 \"x" },
        ];
        foreach (var aenderung in falsch)
            Assert.False(aenderung(info).IstEcht(), aenderung(info).ToString());
    }

    [Fact]
    public void Angaben_des_Releases_bleiben_erhalten()
    {
        var r = Releases.Release("v0.2.1");
        r["body"] = new string('x', UpdateQuelle.MaxNotizen + 10);
        var info = ReleaseAuswahl.Waehlen(Releases.Liste(r), UpdateKanal.Stabil, V("0.2.0"));
        Assert.NotNull(info);
        Assert.Equal("v0.2.1", info.Tag);
        Assert.Equal("Cavea-0.2.1-win-x64.msi", info.Installer);
        Assert.Equal(r["assets"]![0]!["url"]!.GetValue<string>(), info.InstallerAdresse);
        Assert.Equal(r["assets"]![1]!["url"]!.GetValue<string>(), info.PruefsummenAdresse);
        Assert.Equal(100, info.InstallerGroesse);
        Assert.Equal($"{UpdateQuelle.ReleaseSeite}/tag/v0.2.1", info.Seite);
        Assert.Equal(UpdateQuelle.MaxNotizen + 1, info.Notizen.Length);
        Assert.EndsWith("…", info.Notizen, StringComparison.Ordinal);
        Assert.Throws<UpdateFehler>(() => ReleaseAuswahl.Waehlen("{\"message\":\"API rate limit exceeded\"}"u8, UpdateKanal.Stabil, V("0.2.0")));
        Assert.Throws<UpdateFehler>(() => ReleaseAuswahl.Waehlen("kein json"u8, UpdateKanal.Stabil, V("0.2.0")));
    }

    [Fact]
    public void Pruefsummen_werden_ueber_den_Dateinamen_gefunden()
    {
        var hash = new string('A', 64);
        var summen = $"{new string('b', 64)} *Cavea-0.2.1-win-x64.zip\r\n{hash}  Cavea-0.2.1-win-x64.msi\r\nkaputt Cavea-0.2.2.msi\n";
        Assert.Equal(new string('a', 64), ReleaseAuswahl.ErwartetePruefsumme(summen, "Cavea-0.2.1-win-x64.msi"));
        Assert.Equal(new string('b', 64), ReleaseAuswahl.ErwartetePruefsumme(summen, "Cavea-0.2.1-win-x64.zip"));
        Assert.Null(ReleaseAuswahl.ErwartetePruefsumme(summen, "Cavea-0.2.2.msi"));
        Assert.Null(ReleaseAuswahl.ErwartetePruefsumme(summen, "fehlt.msi"));
    }

    /// <summary>Das Format, das der Release-Workflow schreibt (Assets mit API- und Download-Adresse, CRLF-Prüfsummen).</summary>
    [Fact]
    public void Das_Format_des_Release_Workflows_wird_verstanden()
    {
        var json = """
            [{"url":"https://api.github.com/repos/axelcypher/cavea-twitch/releases/261","tag_name":"v0.3.0","name":"Cavea 0.3.0","body":"Neu",
              "draft":false,"prerelease":false,"html_url":"https://github.com/axelcypher/cavea-twitch/releases/tag/v0.3.0",
              "published_at":"2026-12-01T12:00:00Z","assets":[
              {"url":"https://api.github.com/repos/axelcypher/cavea-twitch/releases/assets/3001","name":"Cavea-0.3.0-win-x64.zip","size":90000000,
               "browser_download_url":"https://github.com/axelcypher/cavea-twitch/releases/download/v0.3.0/Cavea-0.3.0-win-x64.zip"},
              {"url":"https://api.github.com/repos/axelcypher/cavea-twitch/releases/assets/3002","name":"Cavea-0.3.0-win-x64.zip.sig","size":400,
               "browser_download_url":"https://github.com/axelcypher/cavea-twitch/releases/download/v0.3.0/Cavea-0.3.0-win-x64.zip.sig"},
              {"url":"https://api.github.com/repos/axelcypher/cavea-twitch/releases/assets/3003","name":"Cavea-0.3.0-win-x64.msi","size":95000000,
               "browser_download_url":"https://github.com/axelcypher/cavea-twitch/releases/download/v0.3.0/Cavea-0.3.0-win-x64.msi"},
              {"url":"https://api.github.com/repos/axelcypher/cavea-twitch/releases/assets/3004","name":"SHA256SUMS.txt","size":200,
               "browser_download_url":"https://github.com/axelcypher/cavea-twitch/releases/download/v0.3.0/SHA256SUMS.txt"}]}]
            """;
        var info = ReleaseAuswahl.Waehlen(Encoding.UTF8.GetBytes(json), UpdateKanal.Stabil, V("0.2.0"));
        Assert.NotNull(info);
        Assert.Equal(("0.3.0", "Cavea-0.3.0-win-x64.msi", 95_000_000L), (info.Version, info.Installer, info.InstallerGroesse));
        Assert.Equal(UpdateQuelle.AssetApiPraefix + "3003", info.InstallerAdresse);
        Assert.Equal(UpdateQuelle.AssetApiPraefix + "3004", info.PruefsummenAdresse);
        Assert.True(info.IstEcht());
        var summen = "08d0097d339416dadbbd60963ba1964eb9848d0d2aa531009393a4137eb38160  Cavea-0.3.0-win-x64.msi\r\n"
            + "c06e862c72de69c58531beb22e0841cf37f4359d7580675da1491d274ea4e5f2  Cavea-0.3.0-win-x64.zip\r\n";
        Assert.Equal("08d0097d339416dadbbd60963ba1964eb9848d0d2aa531009393a4137eb38160", ReleaseAuswahl.ErwartetePruefsumme(summen, info.Installer));
        Assert.Null(ReleaseAuswahl.Waehlen(Encoding.UTF8.GetBytes(json), UpdateKanal.Stabil, V("0.3.0")));
    }

    [Fact]
    public void Das_Intervall_wird_beschnitten()
    {
        Assert.Equal(TimeSpan.FromHours(1), new UpdateKonfiguration(true, UpdateKanal.Stabil, 0).Intervall);
        Assert.Equal(TimeSpan.FromHours(6), UpdateKonfiguration.Standard.Intervall);
        Assert.Equal(TimeSpan.FromHours(720), new UpdateKonfiguration(true, UpdateKanal.Stabil, 9999).Intervall);
    }

    [Fact]
    public void Nach_Fehlschlaegen_waechst_die_Wartezeit_bis_zum_Intervall()
    {
        var intervall = TimeSpan.FromHours(6);
        Assert.Equal(TimeSpan.FromMinutes(2), Pruefplan.Wiederholung(1, intervall));
        Assert.Equal(TimeSpan.FromMinutes(4), Pruefplan.Wiederholung(2, intervall));
        Assert.Equal(TimeSpan.FromHours(6), Pruefplan.Wiederholung(30, intervall));
        Assert.Equal(TimeSpan.FromHours(1), Pruefplan.Wiederholung(30, TimeSpan.FromHours(1)));
    }

    [Fact]
    public void Nur_die_erlaubten_Speicher_Hosts_sind_Umleitungsziele()
    {
        Assert.True(UpdateQuelle.IstErlaubteUmleitung(new Uri("https://objects.githubusercontent.com/x?sig=1")));
        Assert.True(UpdateQuelle.IstErlaubteUmleitung(new Uri("https://release-assets.githubusercontent.com/x")));
        Assert.True(UpdateQuelle.IstErlaubteUmleitung(new Uri("https://github-releases.githubusercontent.com/x")));
        Assert.False(UpdateQuelle.IstErlaubteUmleitung(new Uri("http://objects.githubusercontent.com/x")));
        Assert.False(UpdateQuelle.IstErlaubteUmleitung(new Uri("https://objects.githubusercontent.com.boese.example/x")));
        Assert.False(UpdateQuelle.IstErlaubteUmleitung(new Uri("https://objects.githubusercontent.com:8443/x")));
        Assert.False(UpdateQuelle.IstErlaubteUmleitung(new Uri("https://nutzer@objects.githubusercontent.com/x")));
        Assert.False(UpdateQuelle.IstErlaubteUmleitung(new Uri("https://api.github.com/x")));
        Assert.False(UpdateQuelle.IstErlaubteUmleitung(null));
    }

    /// <summary>Code-Review: Nur Tags genau „v&lt;version&gt;“ werden angeboten, sonst scheitert die Installation an IstEcht.</summary>
    [Fact]
    public void Nur_Tags_genau_v_version_werden_angeboten()
    {
        Assert.Null(Waehlen(UpdateKanal.Stabil, "0.2.0", Releases.Release("vv0.3.0")));
        Assert.Null(Waehlen(UpdateKanal.Stabil, "0.2.0", Releases.Release("v0.3.0+build.7")));
        Assert.Equal("0.3.0", Waehlen(UpdateKanal.Stabil, "0.2.0", Releases.Release("v0.3.0")));
    }
}
