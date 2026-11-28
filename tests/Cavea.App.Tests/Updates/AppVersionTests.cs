using System.Reflection;
using System.Reflection.Emit;
using Cavea.App.Updates;
using Cavea.Core.Updates;

namespace Cavea.App.Tests.Updates;

/// <summary>Version und Buildnummer der laufenden Cavea: Anzeige „X.Y.Z (build N)“, Updater nur mit SemVer.</summary>
public sealed class AppVersionTests
{
    [Theory]
    [InlineData("0.6.0", 27, "0.6.0 (build 27)")]
    [InlineData("0.6.0-rc.1", 712, "0.6.0-rc.1 (build 712)")]
    [InlineData("0.6.0", 0, "0.6.0")]
    [InlineData("0.6.0", -1, "0.6.0")]
    public void Die_Anzeige_nennt_die_Buildnummer_nur_wenn_es_eine_gibt(string version, int build, string erwartet) =>
        Assert.Equal(erwartet, AppVersion.Anzeigen(version, build));

    [Theory]
    [InlineData("0.6.0.27", 27)]
    [InlineData("0.6.0.65535", 65535)]
    [InlineData("0.6.0.0", 0)]
    [InlineData("0.6.0", 0)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    [InlineData("kaputt", 0)]
    public void Die_Buildnummer_ist_das_vierte_Feld_der_Dateiversion(string? dateiversion, int erwartet) =>
        Assert.Equal(erwartet, AppVersion.BuildAusDateiversion(dateiversion));

    [Fact]
    public void Ein_Testbuild_meldet_dem_Updater_nur_die_SemVer_Version()
    {
        // So setzen CI und tools\Baue-Paket.ps1 die Attribute; das SDK hängt an die InformationalVersion den Commit an.
        var assembly = TestAssembly("0.6.0+4e00ae1", "0.6.0.27");
        Assert.Equal("0.6.0", AppVersion.Ermitteln(assembly));
        Assert.Equal(27, AppVersion.BuildErmitteln(assembly));
        Assert.Equal("0.6.0 (build 27)", AppVersion.Anzeigen(AppVersion.Ermitteln(assembly), AppVersion.BuildErmitteln(assembly)));
        // Der Updater bekommt dieselbe Version wie das Release und bietet es deshalb nicht an.
        Assert.Equal(0, SemVer.Lesen(AppVersion.Ermitteln(assembly))!.CompareTo(SemVer.Lesen("v0.6.0")!));
    }

    [Fact]
    public void Ein_lokaler_Build_ohne_Nummer_zeigt_nur_die_Version()
    {
        var assembly = TestAssembly("0.6.0-rc.1", "0.6.0");
        Assert.Equal("0.6.0-rc.1", AppVersion.Ermitteln(assembly));
        Assert.Equal(0, AppVersion.BuildErmitteln(assembly));
        Assert.Equal("0.6.0-rc.1", AppVersion.Anzeigen(AppVersion.Ermitteln(assembly), AppVersion.BuildErmitteln(assembly)));
    }

    [Fact]
    public void Die_Update_Anzeigen_nennen_die_Buildnummer()
    {
        Assert.Equal("Installiert: Cavea 0.6.0 (build 27)", UpdateTexte.Installiert("0.6.0", 27));
        Assert.Equal("Installiert: Cavea 0.6.0", UpdateTexte.Installiert("0.6.0", 0));

        var release = new UpdateRelease { Name = "Cavea 0.7.0", Version = "0.7.0", Tag = "v0.7.0", Seite = UpdateQuelle.ReleaseSeite + "/tag/v0.7.0" };
        Assert.Equal("Installiert ist Cavea 0.6.0 (build 27).", new UpdateBestaetigungViewModel(release, "0.6.0", installierbar: true, build: 27).InstalliertText);
        Assert.Equal("Installiert ist Cavea 0.6.0.", new UpdateBestaetigungViewModel(release, "0.6.0", installierbar: false, build: 0).InstalliertText);
    }

    private static AssemblyBuilder TestAssembly(string informationalVersion, string dateiversion)
    {
        var builder = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName($"CaveaVersionTest{Guid.NewGuid():N}"), AssemblyBuilderAccess.Run);
        builder.SetCustomAttribute(Attribut<AssemblyInformationalVersionAttribute>(informationalVersion));
        builder.SetCustomAttribute(Attribut<AssemblyFileVersionAttribute>(dateiversion));
        return builder;
    }

    private static CustomAttributeBuilder Attribut<T>(string wert)
        where T : Attribute =>
        new(typeof(T).GetConstructor([typeof(string)]) ?? throw new InvalidOperationException(typeof(T).Name), [wert]);
}
