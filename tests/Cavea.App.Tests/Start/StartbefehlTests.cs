using Cavea.App.Start;

namespace Cavea.App.Tests.Start;

public sealed class StartbefehlTests
{
    [Fact]
    public void Ohne_Argumente_ist_der_Startbefehl_leer()
    {
        Assert.Same(Startbefehl.Leer, Startbefehl.Lesen([]));
        Assert.Same(Startbefehl.Leer, Startbefehl.Lesen(null));
    }

    [Theory]
    [InlineData("papaplatte")]
    [InlineData("PapaPlatte")]
    [InlineData("@papaplatte")]
    [InlineData("https://www.twitch.tv/papaplatte")]
    [InlineData("twitch.tv/papaplatte/videos")]
    public void Kanal_als_Name_oder_Adresse(string eingabe)
    {
        var befehl = Startbefehl.Lesen(["--kanal", eingabe]);

        Assert.Equal(["papaplatte"], befehl.Kanaele);
        Assert.Empty(befehl.Unbekannt);
    }

    [Fact]
    public void Kanal_mit_Gleichheitszeichen_und_Schalter_in_Grossbuchstaben()
    {
        var befehl = Startbefehl.Lesen(["--kanal=papaplatte", "--KANAL", "gronkh"]);

        Assert.Equal(["papaplatte", "gronkh"], befehl.Kanaele);
    }

    [Fact]
    public void Doppelte_Kanaele_zaehlen_einmal()
    {
        var befehl = Startbefehl.Lesen(["--kanal", "papaplatte", "--kanal", "PAPAPLATTE"]);

        Assert.Equal(["papaplatte"], befehl.Kanaele);
        Assert.Empty(befehl.Unbekannt);
    }

    [Fact]
    public void Ungueltige_Kanaele_und_fremde_Argumente_landen_unter_Unbekannt()
    {
        var befehl = Startbefehl.Lesen(["--kanal", "kein kanal", "--update", "--kanal=https://example.org/x", "--kanal"]);

        Assert.Empty(befehl.Kanaele);
        Assert.Equal(["--kanal kein kanal", "--update", "--kanal=https://example.org/x", "--kanal"], befehl.Unbekannt);
    }

    [Fact]
    public void Ein_Schalter_als_Wert_wird_nicht_als_Kanal_gelesen()
    {
        var befehl = Startbefehl.Lesen(["--kanal", "--kanal", "papaplatte"]);

        // „--kanal“ ist kein Login; der folgende Name steht dann ohne Schalter da.
        Assert.Empty(befehl.Kanaele);
        Assert.Equal(["--kanal --kanal", "papaplatte"], befehl.Unbekannt);
    }

    [Fact]
    public void Hoechstens_zehn_Kanaele()
    {
        var argumente = Enumerable.Range(0, Startbefehl.MaxKanaele + 2).SelectMany(i => new[] { "--kanal", $"kanal{i}" }).ToArray();

        var befehl = Startbefehl.Lesen(argumente);

        Assert.Equal(Startbefehl.MaxKanaele, befehl.Kanaele.Count);
        Assert.Equal(["--kanal kanal10", "--kanal kanal11"], befehl.Unbekannt);
    }

    [Fact]
    public void Lange_Argumente_werden_fuers_Log_gekuerzt()
    {
        var befehl = Startbefehl.Lesen([new string('x', 500) + "\nzweite Zeile"]);

        var eintrag = Assert.Single(befehl.Unbekannt);
        Assert.Equal(101, eintrag.Length);
        Assert.DoesNotContain('\n', eintrag);
    }
}
