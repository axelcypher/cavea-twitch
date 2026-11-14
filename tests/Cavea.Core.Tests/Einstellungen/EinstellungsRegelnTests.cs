using Cavea.Core.Einstellungen;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using E = Cavea.Core.Einstellungen.Einstellungen;

namespace Cavea.Core.Tests.Einstellungen;

public sealed class EinstellungsRegelnTests
{
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(55, 55)]
    [InlineData(100, 100)]
    [InlineData(101, 100)]
    public void Lautstaerke_liegt_zwischen_0_und_100(int eingabe, int erwartet)
    {
        Assert.Equal(erwartet, EinstellungsRegeln.Begrenzen(new E { Lautstaerke = eingabe }).Lautstaerke);
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(100, 100)]
    [InlineData(500, 500)]
    [InlineData(5000, 5000)]
    [InlineData(5001, 5000)]
    public void ChatPuffer_liegt_zwischen_100_und_5000(int eingabe, int erwartet)
    {
        Assert.Equal(erwartet, EinstellungsRegeln.Begrenzen(new E { ChatPuffer = eingabe }).ChatPuffer);
    }

    [Theory]
    [InlineData(199.9, 200)]
    [InlineData(340, 340)]
    [InlineData(1200.5, 1200)]
    [InlineData(double.NaN, 340)]
    [InlineData(double.PositiveInfinity, 340)]
    public void ChatGroesse_liegt_zwischen_200_und_1200(double eingabe, double erwartet)
    {
        Assert.Equal(erwartet, EinstellungsRegeln.Begrenzen(new E { ChatGroesse = eingabe }).ChatGroesse);
    }

    [Fact]
    public void Unbekannte_Enum_Werte_werden_Standard()
    {
        var e = EinstellungsRegeln.Begrenzen(new E { ChatAndockseite = (Andockseite)42, StandardLayout = (MultiviewLayout)7 });

        Assert.Equal(Andockseite.Rechts, e.ChatAndockseite);
        Assert.Equal(MultiviewLayout.Fokus, e.StandardLayout);
    }

    [Theory]
    [InlineData(null, "streamlink")]
    [InlineData("", "streamlink")]
    [InlineData("  C:\\Tools\\streamlink.exe ", "C:\\Tools\\streamlink.exe")]
    public void StreamlinkPfad_wird_getrimmt_oder_Standard(string? eingabe, string erwartet)
    {
        Assert.Equal(erwartet, EinstellungsRegeln.Begrenzen(new E { StreamlinkPfad = eingabe! }).StreamlinkPfad);
    }

    [Theory]
    [InlineData(null, "best")]
    [InlineData(" ", "best")]
    [InlineData(" 720p60,best ", "720p60,best")]
    public void Qualitaet_wird_getrimmt_oder_Standard(string? eingabe, string erwartet)
    {
        Assert.Equal(erwartet, EinstellungsRegeln.Begrenzen(new E { Qualitaet = eingabe! }).Qualitaet);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData(" abc ", "abc")]
    public void ClientId_wird_getrimmt_oder_null(string? eingabe, string? erwartet)
    {
        Assert.Equal(erwartet, EinstellungsRegeln.Begrenzen(new E { TwitchClientId = eingabe }).TwitchClientId);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData(" https://yamtrack.example.org ", "https://yamtrack.example.org")]
    public void YamtrackAdresse_wird_getrimmt_oder_null(string? eingabe, string? erwartet)
    {
        Assert.Equal(erwartet, EinstellungsRegeln.Begrenzen(new E { YamtrackAdresse = eingabe }).YamtrackAdresse);
    }

    [Fact]
    public void Yamtrack_ist_standardmaessig_aus()
    {
        Assert.False(new E().YamtrackAktiv);
        Assert.Null(new E().YamtrackAdresse);
    }

    [Fact]
    public void Hervorhebungen_ohne_Leere_und_Doppelte()
    {
        var e = EinstellungsRegeln.Begrenzen(new E { Hervorhebungen = ["Pog", "", " pog ", "  ", "Kappa", null!] });

        Assert.Equal(["Pog", "Kappa"], e.Hervorhebungen);
    }

    [Fact]
    public void Fehlende_Hervorhebungen_werden_leere_Liste()
    {
        Assert.Empty(EinstellungsRegeln.Begrenzen(new E { Hervorhebungen = null! }).Hervorhebungen);
    }

    [Theory]
    [InlineData(10, 10, 800, 600, true)]
    [InlineData(-1920, -5, 800, 600, true)]
    [InlineData(10, 10, 0, 600, false)]
    [InlineData(10, 10, 800, -1, false)]
    [InlineData(double.NaN, 10, 800, 600, false)]
    [InlineData(10, 10, double.PositiveInfinity, 600, false)]
    public void Ungueltige_Fensterlage_wird_verworfen(double links, double oben, double breite, double hoehe, bool bleibt)
    {
        var lage = new Fensterlage(links, oben, breite, hoehe, false);

        var e = EinstellungsRegeln.Begrenzen(new E { Fenster = lage });

        Assert.Equal(bleibt ? lage : null, e.Fenster);
    }

    [Fact]
    public void Gueltige_Einstellungen_bleiben_dieselbe_Instanz()
    {
        var e = new E { Hervorhebungen = ["a", "b"], Fenster = new Fensterlage(0, 0, 100, 100, true) };

        Assert.Same(e, EinstellungsRegeln.Begrenzen(e));
    }

    [Fact]
    public void Aktuelle_Version_bleibt_unveraendert()
    {
        var e = new E();

        Assert.Same(e, EinstellungsRegeln.Migrieren(e, NullLogger.Instance));
    }
}
