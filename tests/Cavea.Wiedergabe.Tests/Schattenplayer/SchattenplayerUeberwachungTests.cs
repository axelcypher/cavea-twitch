using Cavea.Wiedergabe.Schattenplayer;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Schattenplayer;

public sealed class SchattenplayerUeberwachungTests
{
    private static readonly DateTimeOffset Start = new(2026, 10, 25, 20, 0, 0, TimeSpan.Zero);
    private readonly SchattenplayerUeberwachung _ueberwachung = new(Start);

    [Fact]
    public void Startet_bis_zum_ersten_minute_watched()
    {
        Assert.Equal(SchattenplayerZustand.Startet, _ueberwachung.Zustand);
        Assert.Equal(UeberwachungsErgebnis.Unveraendert, _ueberwachung.Pruefen(Start + TimeSpan.FromMinutes(2)));
        Assert.Equal(SchattenplayerZustand.Startet, _ueberwachung.Zustand);
    }

    [Fact]
    public void Jedes_minute_watched_zaehlt()
    {
        _ueberwachung.MinuteGezaehlt(Start + TimeSpan.FromSeconds(70));
        _ueberwachung.MinuteGezaehlt(Start + TimeSpan.FromSeconds(130));

        Assert.Equal(SchattenplayerZustand.Zaehlt, _ueberwachung.Zustand);
        Assert.Equal(2, _ueberwachung.Minuten);
        Assert.Equal(Start + TimeSpan.FromSeconds(130), _ueberwachung.LetzteMinute);
    }

    [Fact]
    public void Ohne_Start_Ereignis_nach_ueber_zwei_Minuten_ZaehltNicht()
    {
        Assert.Equal(UeberwachungsErgebnis.Geaendert, _ueberwachung.Pruefen(Start + TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1)));

        Assert.Equal(SchattenplayerZustand.ZaehltNicht, _ueberwachung.Zustand);
        Assert.Equal(UeberwachungsErgebnis.Unveraendert, _ueberwachung.Pruefen(Start + TimeSpan.FromMinutes(3)));
    }

    [Fact]
    public void Nach_Aussetzern_erst_ZaehltNicht_dann_Neuladen()
    {
        var letzte = Start + TimeSpan.FromMinutes(1);
        _ueberwachung.MinuteGezaehlt(letzte);

        Assert.Equal(UeberwachungsErgebnis.Unveraendert, _ueberwachung.Pruefen(letzte + TimeSpan.FromMinutes(2)));
        Assert.Equal(UeberwachungsErgebnis.Geaendert, _ueberwachung.Pruefen(letzte + TimeSpan.FromSeconds(121)));
        Assert.Equal(UeberwachungsErgebnis.Unveraendert, _ueberwachung.Pruefen(letzte + TimeSpan.FromMinutes(5)));
        Assert.Equal(UeberwachungsErgebnis.NeuLaden, _ueberwachung.Pruefen(letzte + TimeSpan.FromSeconds(301)));
        Assert.Equal(SchattenplayerZustand.ZaehltNicht, _ueberwachung.Zustand);
    }

    [Fact]
    public void Nach_dem_Neuladen_beginnt_die_Frist_von_vorn()
    {
        var neuGeladen = Start + TimeSpan.FromSeconds(301);
        Assert.Equal(UeberwachungsErgebnis.NeuLaden, _ueberwachung.Pruefen(neuGeladen));

        Assert.Equal(UeberwachungsErgebnis.Unveraendert, _ueberwachung.Pruefen(neuGeladen + TimeSpan.FromMinutes(5)));
        Assert.Equal(UeberwachungsErgebnis.NeuLaden, _ueberwachung.Pruefen(neuGeladen + TimeSpan.FromSeconds(301)));
    }

    [Fact]
    public void Erneutes_Zaehlen_nach_ZaehltNicht()
    {
        _ueberwachung.Pruefen(Start + TimeSpan.FromMinutes(3));

        _ueberwachung.MinuteGezaehlt(Start + TimeSpan.FromMinutes(4));

        Assert.Equal(SchattenplayerZustand.Zaehlt, _ueberwachung.Zustand);
        Assert.Equal(1, _ueberwachung.Minuten);
    }

    [Fact]
    public void Fehler_haelt_die_Pruefung_an_bis_die_Seite_wieder_laedt()
    {
        _ueberwachung.Fehlgeschlagen();

        Assert.Equal(UeberwachungsErgebnis.Unveraendert, _ueberwachung.Pruefen(Start + TimeSpan.FromMinutes(30)));
        Assert.Equal(SchattenplayerZustand.Fehler, _ueberwachung.Zustand);

        var neu = Start + TimeSpan.FromMinutes(31);
        _ueberwachung.SeiteGeladen(neu);
        Assert.Equal(SchattenplayerZustand.Startet, _ueberwachung.Zustand);
        Assert.Equal(UeberwachungsErgebnis.Unveraendert, _ueberwachung.Pruefen(neu + TimeSpan.FromMinutes(2)));
        Assert.Equal(UeberwachungsErgebnis.Geaendert, _ueberwachung.Pruefen(neu + TimeSpan.FromSeconds(121)));
    }

    [Fact]
    public void Neu_geladene_Seite_behaelt_den_Zaehlstand()
    {
        _ueberwachung.MinuteGezaehlt(Start + TimeSpan.FromMinutes(1));

        _ueberwachung.SeiteGeladen(Start + TimeSpan.FromMinutes(2));

        Assert.Equal(SchattenplayerZustand.Zaehlt, _ueberwachung.Zustand);
        Assert.Equal(1, _ueberwachung.Minuten);
    }
}
