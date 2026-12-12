// Grenzfälle der Regel „credman:-Namen unter apps/ nur nach der Namensregel“, übernommen aus dem
// Review von PR #8 (geprüfter Stand a5f723c).
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Einstellungen;
using Xunit;
using E = Cavea.Core.Einstellungen.Einstellungen;

namespace Cavea.Core.Tests.Anmeldedaten;

public sealed class GrenzfaelleUnterAppsTests
{
    [Theory]
    [InlineData("credman:apps/")]
    [InlineData("credman:apps#")]
    [InlineData("credman:APPS#CLIENT_ID")]
    [InlineData("  credman:apps/windows/cavea/oauth#CLIENT_ID  ")]
    [InlineData("credman:apps/windows/cavea/oauth/client id")]
    public void Grenzfaelle_unter_apps_sind_ungueltig(string text)
    {
        var grund = Zugangsverweis.Pruefen(text);
        Assert.NotNull(grund);
        Assert.Contains("vault:apps/<pfad>#<FELD>", grund, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("credman:apps")]
    [InlineData("credman:appsx/y")]
    [InlineData("credman:cavea/apps#x")]
    public void Nur_apps_mit_Trenner_zaehlt(string text) => Assert.Null(Zugangsverweis.Pruefen(text));

    /// <summary>Gespeicherte Altwerte unter apps/ außerhalb der Regel werden beim Laden still zum Standard.</summary>
    [Fact]
    public void Gespeicherter_Altwert_wird_beim_Laden_Standard()
    {
        var e = new E { YamtrackTokenVerweis = "credman:Apps/server/yamtrack/api-cavea/TOKEN" };
        var b = EinstellungsRegeln.Begrenzen(e);
        Assert.Null(b.YamtrackTokenVerweis);
    }
}
