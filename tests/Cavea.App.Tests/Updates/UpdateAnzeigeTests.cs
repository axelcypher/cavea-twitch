using System.Security.Cryptography;
using Cavea.App.Infrastruktur;
using Cavea.App.Tests.Hilfen;
using Cavea.App.Updates;
using Cavea.Core.Updates;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cavea.App.Tests.Updates;

/// <summary>Texte, Hinweis im Hauptfenster und die Windows-Teile des Updaters, die ohne msiexec prüfbar sind.</summary>
public sealed class UpdateAnzeigeTests
{
    private static readonly UpdateRelease Release = new() { Version = "1.2.0", Tag = "v1.2.0", Seite = UpdateQuelle.ReleaseSeite + "/tag/v1.2.0" };

    [Fact]
    public void Der_UpgradeCode_ist_der_des_Installers()
    {
        var wxs = File.ReadAllText(Path.Combine(RepoWurzel(), "installer", "Package.wxs"));
        Assert.Contains($"UpgradeCode=\"{WindowsUpdateSystem.UpgradeCode.Trim('{', '}')}\"", wxs, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Texte_nennen_Version_Zugang_und_Knopf()
    {
        var status = new UpdateStatus { Aktuell = "1.1.0", Verfuegbar = Release, Installierbar = true, TokenGenutzt = false };
        Assert.Equal("Cavea 1.2.0 ist verfügbar.", UpdateTexte.Verfuegbar(status, TimeZoneInfo.Utc));
        Assert.Equal("1.2.0 installieren …", UpdateTexte.Installieren(status));
        Assert.Equal("1.2.0 herunterladen …", UpdateTexte.Installieren(status with { Installierbar = false }));
        Assert.StartsWith("Zugang: kein Token.", UpdateTexte.Zugang(status), StringComparison.Ordinal);
        Assert.Contains(
            Cavea.Core.Anmeldedaten.Zugangstexte.Fehlt("latinum/github/releases", "apps/extern/github/latinum-releases-read#TOKEN"),
            UpdateTexte.Zugang(status),
            StringComparison.Ordinal);
        Assert.Equal("cmdkey /generic:latinum/github/releases /user:latinum /pass", UpdateTexte.CmdkeyBefehl);

        var laedt = status with { Taetigkeit = UpdateTaetigkeit.Laedt, Geladen = 512 * 1024, Gesamt = 1024 * 1024 };
        Assert.Equal(50, UpdateTexte.Fortschritt(laedt));
        Assert.Null(UpdateTexte.Fortschritt(status));
    }

    [Fact]
    public void Der_Hinweis_erscheint_bei_der_Ankuendigung_und_nach_einem_gescheiterten_Update()
    {
        var dienst = FakeUpdates.Dienst();
        var dialoge = Substitute.For<IDialogDienst>();
        using var hinweis = new UpdateHinweisViewModel(dienst, new SofortUiThread(), dialoge, NullLogger<UpdateHinweisViewModel>.Instance);
        hinweis.Starten();
        dienst.Received(1).Starten();
        Assert.False(hinweis.LeisteSichtbar);

        dienst.Hinweis += Raise.Event<EventHandler<UpdateHinweis>>(dienst, new UpdateHinweis("1.2.0", Ankuendigen: true));
        Assert.True(hinweis.LeisteSichtbar);
        Assert.Equal("Cavea 1.2.0 ist verfügbar.", hinweis.LeisteText);
        hinweis.SpaeterCommand.Execute(null);
        Assert.False(hinweis.LeisteSichtbar);

        dienst.Status.Returns(new UpdateStatus { Verfuegbar = Release, Installierbar = true, Installationen = 1, InstallFehler = "Der Installer endete mit 1603." });
        dienst.StatusGeaendert += Raise.Event();
        Assert.True(hinweis.LeisteSichtbar);
        Assert.True(hinweis.LeisteIstFehler);
        Assert.Equal("Update 1.2.0 installieren …", hinweis.EintragText);

        dienst.When(d => d.Fragen()).Do(_ => throw new UpdateFehler("Kein Update verfügbar."));
        hinweis.InstallierenCommand.Execute(null);
        dialoge.Received(1).Fehler("Update", "Kein Update verfügbar.");
    }

    [Theory]
    [InlineData(@"C:\Program Files\Cavea\", @"C:\Program Files\Cavea", true)]
    [InlineData(@"C:\program files\cavea", @"C:\Program Files\Cavea\", true)]
    [InlineData(@"C:\Tools\Cavea\", @"C:\Program Files\Cavea", false)]
    [InlineData(@"C:\Program Files\Cavea\", null, false)]
    public void Installierbar_nur_aus_dem_Installationsordner(string laufend, string? ordner, bool erwartet) =>
        Assert.Equal(erwartet, WindowsUpdateSystem.IstImInstallOrdner(laufend, ordner));

    [Fact]
    public void Der_Installer_wird_vor_dem_Start_gesperrt_und_erneut_geprueft()
    {
        var pfad = Path.Combine(Path.GetTempPath(), $"cavea-test-{Guid.NewGuid():N}.msi");
        byte[] daten = [1, 2, 3, 4];
        File.WriteAllBytes(pfad, daten);
        try
        {
            var hex = Convert.ToHexStringLower(SHA256.HashData(daten));
            Assert.Throws<UpdateFehler>(() => WindowsUpdateSystem.GeprueftOeffnen(pfad, new string('0', 64)));
            using (WindowsUpdateSystem.GeprueftOeffnen(pfad, hex))
                Assert.Throws<IOException>(() => File.WriteAllBytes(pfad, [9]));
            Assert.Equal(daten, File.ReadAllBytes(pfad));
        }
        finally
        {
            File.Delete(pfad);
        }
    }

    private static string RepoWurzel()
    {
        for (var ordner = new DirectoryInfo(AppContext.BaseDirectory); ordner is not null; ordner = ordner.Parent)
        {
            if (File.Exists(Path.Combine(ordner.FullName, "Cavea.slnx")))
                return ordner.FullName;
        }

        throw new InvalidOperationException("Cavea.slnx nicht gefunden.");
    }
}
