using Cavea.App.Infrastruktur;
using Microsoft.Win32;

namespace Cavea.App.Tests.Infrastruktur;

/// <summary>Gegen einen eigenen Testschlüssel unter HKCU, nie gegen den echten Run-Schlüssel; danach wird er gelöscht.</summary>
public sealed class RegistryWindowsStartTests : IDisposable
{
    private const string Programm = @"C:\Program Files\Cavea\Cavea.exe";
    private readonly string _schluessel = $@"Software\Cavea.Tests.{Guid.NewGuid():N}";

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_schluessel, throwOnMissingSubKey: false);

    [Fact]
    public void Einrichten_schreibt_den_Pfad_in_Anfuehrungszeichen_und_Ausschalten_entfernt_ihn()
    {
        var start = new RegistryWindowsStart(Registry.CurrentUser, _schluessel, Programm);
        Assert.False(start.IstEingerichtet);

        start.Einrichten(true);

        Assert.True(start.IstEingerichtet);
        using (var schluessel = Registry.CurrentUser.OpenSubKey(_schluessel))
            Assert.Equal($"\"{Programm}\"", schluessel!.GetValue(RegistryWindowsStart.WertName));

        start.Einrichten(false);
        start.Einrichten(false);

        Assert.False(start.IstEingerichtet);
    }

    [Fact]
    public void Erneutes_Einrichten_schreibt_den_neuen_Pfad()
    {
        new RegistryWindowsStart(Registry.CurrentUser, _schluessel, @"D:\alt\Cavea.exe").Einrichten(true);

        new RegistryWindowsStart(Registry.CurrentUser, _schluessel, Programm).Einrichten(true);

        using var schluessel = Registry.CurrentUser.OpenSubKey(_schluessel);
        Assert.Equal($"\"{Programm}\"", schluessel!.GetValue(RegistryWindowsStart.WertName));
    }
}
