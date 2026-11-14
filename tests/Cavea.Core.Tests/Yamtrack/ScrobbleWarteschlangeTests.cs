using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Yamtrack;
using Xunit;

namespace Cavea.Core.Tests.Yamtrack;

public sealed class ScrobbleWarteschlangeTests
{
    private readonly ScrobbleWarteschlange _schlange = new();

    [Fact]
    public void Neuer_Stand_derselben_Sitzung_und_Kategorie_ersetzt_den_alten()
    {
        _schlange.Einreihen(Bericht("s1", 3));
        _schlange.Einreihen(Bericht("s2", 1));
        _schlange.Einreihen(Bericht("s1", 7));

        Assert.Equal([("s1", 7), ("s2", 1)], _schlange.Berichte.Select(b => (b.SitzungsId, b.Minuten)));
    }

    [Fact]
    public void Aelterer_Stand_ersetzt_keinen_neueren()
    {
        _schlange.Einreihen(Bericht("s1", 7));

        Assert.False(_schlange.Einreihen(Bericht("s1", 3)));
        Assert.Equal(7, Assert.Single(_schlange.Berichte).Minuten);
    }

    [Fact]
    public void Kategoriewechsel_behaelt_beide_Berichte_in_Reihenfolge()
    {
        _schlange.Einreihen(Bericht("s1", 3, "509658"));
        _schlange.Einreihen(Bericht("s1", 5, "32982"));
        _schlange.Einreihen(Bericht("s1", 9, "32982"));

        Assert.Equal([(3, "509658"), (9, "32982")], _schlange.Berichte.Select(b => (b.Minuten, b.KategorieId!)));
    }

    [Fact]
    public void Gesendeter_Bericht_der_inzwischen_ersetzt_wurde_laesst_den_neueren_stehen()
    {
        _schlange.Einreihen(Bericht("s1", 3));
        var unterwegs = _schlange.Naechster!;
        _schlange.Einreihen(Bericht("s1", 4));

        Assert.False(_schlange.Entfernen(unterwegs));
        Assert.Equal(4, Assert.Single(_schlange.Berichte).Minuten);

        Assert.True(_schlange.Entfernen(_schlange.Naechster!));
        Assert.Equal(0, _schlange.Anzahl);
    }

    [Fact]
    public void Laden_macht_aus_offenen_Staenden_letzte_Berichte()
    {
        var datei = new WarteschlangenDatei
        {
            Berichte = [Bericht("s1", 2), Bericht("s2", 1)],
            Offen = [Bericht("s1", 5), Bericht("s3", 4)],
        };

        _schlange.Laden(datei);

        Assert.Equal([("s1", 5), ("s2", 1), ("s3", 4)], _schlange.Berichte.Select(b => (b.SitzungsId, b.Minuten)));
        Assert.Empty(_schlange.Offen);
    }

    [Fact]
    public void Laden_ueberspringt_ungueltige_Eintraege()
    {
        _schlange.Laden(new WarteschlangenDatei { Berichte = [Bericht("", 3), Bericht("s1", 0), Bericht("s2", 2)] });

        Assert.Equal("s2", Assert.Single(_schlange.Berichte).SitzungsId);
    }

    [Fact]
    public void Einreihen_entfernt_ueberholte_offene_Staende()
    {
        _schlange.OffenSetzen([Bericht("s1", 4), Bericht("s2", 2)]);

        _schlange.Einreihen(Bericht("s1", 4));

        Assert.Equal("s2", Assert.Single(_schlange.Offen).SitzungsId);
    }

    [Fact]
    public void Laenge_ist_begrenzt_und_die_aeltesten_fallen_heraus()
    {
        for (var i = 0; i < ScrobbleWarteschlange.HoechsteLaenge + 5; i++)
            _schlange.Einreihen(Bericht($"s{i}", 1));

        Assert.Equal(ScrobbleWarteschlange.HoechsteLaenge, _schlange.Anzahl);
        Assert.Equal("s5", _schlange.Naechster!.SitzungsId);
    }

    internal static ScrobbleBericht Bericht(string sitzung, int minuten, string kategorie = "509658") =>
        new(sitzung, "71092938", "xqc", "xQc", null, minuten, TestWerte.Start, TestWerte.Start.AddMinutes(minuten), kategorie, "Kategorie", "40000000001", "Titel");
}
