using System.Text;
using Cavea.App.Infrastruktur;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cavea.App.Tests.Infrastruktur;

public sealed class WindowsAnmeldedatenTests
{
    [Fact]
    public void Kennwort_von_cmdkey_ist_UTF16()
    {
        Assert.Equal("abc123", WindowsAnmeldedaten.Dekodieren(Encoding.Unicode.GetBytes("abc123")));
        Assert.Equal("äöü", WindowsAnmeldedaten.Dekodieren(Encoding.Unicode.GetBytes("äöü\0")));
    }

    [Fact]
    public void Kennwort_anderer_Werkzeuge_ist_UTF8()
    {
        Assert.Equal("https://yamtrack.example.org", WindowsAnmeldedaten.Dekodieren(Encoding.UTF8.GetBytes("https://yamtrack.example.org")));
        Assert.Equal("Grüße", WindowsAnmeldedaten.Dekodieren(Encoding.UTF8.GetBytes("Grüße")));
    }

    [Fact]
    public void Unlesbares_Kennwort_ergibt_null() =>
        Assert.Null(WindowsAnmeldedaten.Dekodieren([0xFF, 0xFE, 0x00]));

    [Fact]
    public void Einen_fehlenden_Eintrag_meldet_die_echte_Anmeldeinformationsverwaltung_als_null()
    {
        var anmeldedaten = new WindowsAnmeldedaten(NullLogger<WindowsAnmeldedaten>.Instance);

        Assert.Null(anmeldedaten.Lesen($"cavea-test/gibt-es-nicht/{Guid.NewGuid():N}"));
    }

    [Fact]
    public void Ein_fehlender_Eintrag_ist_nicht_vorhanden()
    {
        var anmeldedaten = new WindowsAnmeldedaten(NullLogger<WindowsAnmeldedaten>.Instance);

        Assert.False(anmeldedaten.Vorhanden($"cavea-test/gibt-es-nicht/{Guid.NewGuid():N}"));
    }

    [Fact]
    public void Zu_lange_oder_leere_Werte_lehnt_Cavea_ab_bevor_Windows_sie_sieht()
    {
        var anmeldedaten = new WindowsAnmeldedaten(NullLogger<WindowsAnmeldedaten>.Instance);
        var ziel = $"cavea-test/nie-geschrieben/{Guid.NewGuid():N}";

        Assert.Throws<ArgumentException>(() => anmeldedaten.Schreiben(ziel, new string('x', (WindowsAnmeldedaten.MaxKennwortBytes / 2) + 1)));
        Assert.ThrowsAny<ArgumentException>(() => anmeldedaten.Schreiben(ziel, string.Empty));
        Assert.False(anmeldedaten.Vorhanden(ziel));
    }
}
