using Cavea.Wiedergabe.Mpv;
using Cavea.Wiedergabe.Stream;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Mpv;

public sealed class MpvLageTests
{
    private readonly MpvLage _lage = new();

    [Fact]
    public void Startet_bis_zum_ersten_Bild()
    {
        _lage.Anwenden(new MpvDateiStartet());
        _lage.Anwenden(new MpvDateiGeladen());
        _lage.Anwenden(new MpvEigenschaftGeaendert("core-idle", false));

        Assert.Equal(WiedergabeZustand.Startet, _lage.Zustand);
    }

    [Fact]
    public void Spielt_nach_dem_ersten_Bild_ohne_Leerlauf()
    {
        _lage.Anwenden(new MpvWiedergabeBegonnen());
        Assert.Equal(WiedergabeZustand.Puffert, _lage.Zustand);

        _lage.Anwenden(new MpvEigenschaftGeaendert("core-idle", false));
        Assert.Equal(WiedergabeZustand.Spielt, _lage.Zustand);
    }

    [Theory]
    [InlineData("paused-for-cache", true, WiedergabeZustand.Puffert)]
    [InlineData("paused-for-cache", false, WiedergabeZustand.Spielt)]
    [InlineData("paused-for-cache", null, WiedergabeZustand.Spielt)]
    [InlineData("core-idle", true, WiedergabeZustand.Puffert)]
    [InlineData("core-idle", null, WiedergabeZustand.Puffert)]
    [InlineData("eof-reached", true, WiedergabeZustand.Spielt)]
    public void Eigenschaften_waehrend_der_Wiedergabe(string name, bool? wert, WiedergabeZustand erwartet)
    {
        _lage.Anwenden(new MpvWiedergabeBegonnen());
        _lage.Anwenden(new MpvEigenschaftGeaendert("core-idle", false));

        _lage.Anwenden(new MpvEigenschaftGeaendert(name, wert));

        Assert.Equal(erwartet, _lage.Zustand);
    }

    [Fact]
    public void Neue_Datei_beginnt_wieder_bei_Startet()
    {
        _lage.Anwenden(new MpvWiedergabeBegonnen());
        _lage.Anwenden(new MpvEigenschaftGeaendert("core-idle", false));

        _lage.Anwenden(new MpvDateiStartet());

        Assert.Equal(WiedergabeZustand.Startet, _lage.Zustand);
    }

    [Fact]
    public void Zuruecksetzen_vergisst_alles()
    {
        _lage.Anwenden(new MpvWiedergabeBegonnen());
        _lage.Anwenden(new MpvEigenschaftGeaendert("core-idle", false));

        _lage.Zuruecksetzen();
        _lage.Anwenden(new MpvWiedergabeBegonnen());

        Assert.Equal(WiedergabeZustand.Puffert, _lage.Zustand);
    }
}
