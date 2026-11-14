using Cavea.Core.Kanaele;
using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Yamtrack;
using Xunit;
using static Cavea.Core.Tests.Yamtrack.YamtrackWerte;

namespace Cavea.Core.Tests.Yamtrack;

public sealed class ZuschauSitzungenTests
{
    private static readonly TimeSpan Takt = TimeSpan.FromSeconds(30);

    private readonly ZuschauSitzungen _sitzungen = new(id => $"https://bild.test/{id}.png", Kennungen());
    private readonly List<ScrobbleBericht> _berichte = [];
    private DateTimeOffset _jetzt = TestWerte.Start;

    [Fact]
    public void Erster_Bericht_kommt_nach_der_ersten_vollen_Minute_mit_Kanaldaten()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));
        Laufen(TimeSpan.FromSeconds(30));
        Assert.Empty(_berichte);

        Laufen(TimeSpan.FromSeconds(30));

        var bericht = Assert.Single(_berichte);
        Assert.Equal("s1", bericht.SitzungsId);
        Assert.Equal(1, bericht.Minuten);
        Assert.Equal(("71092938", "xqc", "xQc"), (bericht.KanalId, bericht.Login, bericht.Anzeigename));
        Assert.Equal("https://bild.test/71092938.png", bericht.Profilbild);
        Assert.Equal(TestWerte.Start, bericht.GestartetAm);
        Assert.Equal(_jetzt, bericht.BerichtetAm);
        Assert.Equal(("509658", "Just Chatting", "40000000001"), (bericht.KategorieId, bericht.KategorieName, bericht.StreamId));
    }

    [Fact]
    public void Regelmaessige_Berichte_liegen_hoechstens_fuenf_Minuten_auseinander_und_sind_kumulativ()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));

        Laufen(TimeSpan.FromMinutes(30));
        Abgleichen();

        Assert.All(_berichte, b => Assert.Equal("s1", b.SitzungsId));
        Assert.Equal(_berichte.Select(b => b.Minuten).Order(), _berichte.Select(b => b.Minuten));
        Assert.Equal(1, _berichte[0].Minuten);
        Assert.Equal(30, _berichte[^1].Minuten);
        var zeiten = _berichte.Select(b => b.BerichtetAm).Prepend(TestWerte.Start).ToList();
        Assert.All(zeiten.Zip(zeiten.Skip(1)), paar => Assert.InRange(paar.Second - paar.First, TimeSpan.Zero, TimeSpan.FromMinutes(5)));
        Assert.InRange(_berichte.Count, 6, 9);
    }

    [Fact]
    public void Ende_der_Sitzung_meldet_den_Rest_kaufmaennisch_gerundet()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));
        Laufen(TimeSpan.FromSeconds(150));
        Assert.Equal([1], _berichte.Select(b => b.Minuten));

        Abgleichen();

        Assert.Equal([1, 3], _berichte.Select(b => b.Minuten));
        Assert.All(_berichte, b => Assert.Equal("s1", b.SitzungsId));
    }

    [Fact]
    public void Unter_einer_halben_Minute_wird_nichts_gemeldet()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));
        Vorstellen(TimeSpan.FromSeconds(20));

        Abgleichen();

        Assert.Empty(_berichte);
    }

    [Fact]
    public void Jede_Kachel_im_Multiview_zaehlt_voll_auch_derselbe_Kanal_doppelt()
    {
        var kacheln = new[]
        {
            Stelle("kachel-1", Xqc, Abspielzustand.Spielt),
            Stelle("kachel-2", Papaplatte, Abspielzustand.Spielt),
            Stelle("kachel-3", Zweiter, Abspielzustand.Spielt),
            Stelle("tab-2", Xqc, Abspielzustand.Spielt),
        };
        Abgleichen(kacheln);

        Laufen(TimeSpan.FromMinutes(10));
        Assert.Equal(4, _sitzungen.ZaehlendeStellen(_jetzt));
        Abgleichen();

        var letzte = _berichte.GroupBy(b => b.SitzungsId).Select(g => g.Last()).ToList();
        Assert.Equal(4, letzte.Count);
        Assert.All(letzte, b => Assert.Equal(10, b.Minuten));
        Assert.Equal(2, letzte.Count(b => b.KanalId == Xqc.Id));
    }

    [Fact]
    public void Nur_Wiedergabe_zaehlt_nicht_offline_gestoppt_oder_startend()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Steht));
        Laufen(TimeSpan.FromMinutes(3));
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Steht, LiveStatusOffline()));
        Laufen(TimeSpan.FromMinutes(3));

        Assert.Empty(_berichte);
        Assert.Equal(0, _sitzungen.ZaehlendeStellen(_jetzt));
    }

    [Fact]
    public void Kurzes_Puffern_nach_Wiedergabe_zaehlt_Dauerpuffern_nicht()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));
        Vorstellen(TimeSpan.FromSeconds(60));
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Puffert));
        Vorstellen(TimeSpan.FromSeconds(20));
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));
        Vorstellen(TimeSpan.FromSeconds(60));
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Puffert));

        // Hängt der Stream zehn Minuten im Puffern, zählen davon nur die ersten 30 Sekunden.
        Laufen(TimeSpan.FromMinutes(10));
        Abgleichen();

        // 60 + 20 + 60 + 30 Sekunden = 2,83 Minuten, gerundet 3.
        Assert.Equal(3, _berichte[^1].Minuten);
    }

    [Fact]
    public void Puffern_beim_Start_zaehlt_nicht()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Steht));
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Puffert));
        Laufen(TimeSpan.FromSeconds(25));
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));
        Laufen(TimeSpan.FromSeconds(60));

        Assert.Equal(TestWerte.Start + TimeSpan.FromSeconds(25), Assert.Single(_berichte).GestartetAm);
    }

    [Fact]
    public void Stummschalten_ist_kein_Zustand_eine_stumme_Kachel_spielt_weiter()
    {
        // Ton gehört der Oberfläche; für die Buchhaltung zählt nur, dass mpv spielt.
        Abgleichen(Stelle("leise", Xqc, Abspielzustand.Spielt), Stelle("laut", Papaplatte, Abspielzustand.Spielt));
        Laufen(TimeSpan.FromMinutes(2));

        Assert.Equal(2, _berichte.Select(b => b.SitzungsId).Distinct().Count());
    }

    [Fact]
    public void Pause_bis_dreissig_Minuten_setzt_die_Sitzung_fort()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));
        Laufen(TimeSpan.FromMinutes(2));
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Steht));
        Laufen(TimeSpan.FromMinutes(29));
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));
        Laufen(TimeSpan.FromMinutes(2));
        Abgleichen();

        Assert.All(_berichte, b => Assert.Equal("s1", b.SitzungsId));
        Assert.Equal(4, _berichte[^1].Minuten);
    }

    [Fact]
    public void Pause_ueber_dreissig_Minuten_beginnt_eine_neue_Sitzung()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));
        Laufen(TimeSpan.FromMinutes(2));
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Steht));
        Laufen(TimeSpan.FromMinutes(31));
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));
        Laufen(TimeSpan.FromMinutes(1));

        Assert.Equal([("s1", 2), ("s2", 1)], _berichte.Select(b => (b.SitzungsId, b.Minuten)).Distinct().TakeLast(2));
        Assert.Equal(TestWerte.Start + TimeSpan.FromMinutes(2), _berichte.Last(b => b.SitzungsId == "s1").BerichtetAm);
    }

    [Fact]
    public void Standby_zaehlt_nicht_und_beendet_die_Sitzung()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));
        Laufen(TimeSpan.FromMinutes(2));

        // Der Rechner schläft acht Stunden, mpv meldet danach weiter „spielt“.
        Vorstellen(TimeSpan.FromHours(8));
        Laufen(TimeSpan.FromMinutes(1));
        Abgleichen();

        Assert.Equal([("s1", 1), ("s1", 2), ("s2", 1)], _berichte.Select(b => (b.SitzungsId, b.Minuten)).ToList());
    }

    [Fact]
    public void Stream_Neustart_mit_neuer_Stream_ID_beginnt_eine_neue_Sitzung()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt, Live(Xqc, streamId: "alt")));
        Laufen(TimeSpan.FromMinutes(3));

        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt, Live(Xqc, streamId: "neu")));
        Laufen(TimeSpan.FromMinutes(2));
        Abgleichen();

        var alt = _berichte.Where(b => b.SitzungsId == "s1").ToList();
        var neu = _berichte.Where(b => b.SitzungsId == "s2").ToList();
        Assert.Equal(3, alt[^1].Minuten);
        Assert.All(alt, b => Assert.Equal("alt", b.StreamId));
        Assert.Equal(2, neu[^1].Minuten);
        Assert.All(neu, b => Assert.Equal("neu", b.StreamId));
    }

    [Fact]
    public void Kategoriewechsel_meldet_sofort_mit_der_alten_Kategorie_und_danach_mit_der_neuen()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt, Live(Xqc, kategorieId: "509658", kategorie: "Just Chatting")));
        Laufen(TimeSpan.FromMinutes(3));
        var vorher = _berichte.Count;

        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt, Live(Xqc, kategorieId: "32982", kategorie: "Grand Theft Auto V")));

        var wechsel = Assert.Single(_berichte.Skip(vorher));
        Assert.Equal((3, "509658", "Just Chatting"), (wechsel.Minuten, wechsel.KategorieId, wechsel.KategorieName));

        Laufen(TimeSpan.FromMinutes(2));
        Abgleichen();
        Assert.Equal((5, "32982", "Grand Theft Auto V"), (_berichte[^1].Minuten, _berichte[^1].KategorieId, _berichte[^1].KategorieName));
        Assert.All(_berichte, b => Assert.Equal("s1", b.SitzungsId));
    }

    [Fact]
    public void Unbekannte_Kategorie_wird_ohne_Zwischenbericht_uebernommen()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt, live: null) with { Live = null });
        Laufen(TimeSpan.FromSeconds(90));
        var vorher = _berichte.Count;

        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));

        Assert.Equal(vorher, _berichte.Count);
        Assert.Null(_berichte[^1].KategorieId);
        Laufen(TimeSpan.FromMinutes(1));
        Abgleichen();
        Assert.Equal(("509658", 3), (_berichte[^1].KategorieId, _berichte[^1].Minuten));
    }

    [Fact]
    public void Anhalten_meldet_den_Stand_sofort()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));
        Laufen(TimeSpan.FromSeconds(150));

        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Steht));

        Assert.Equal([1, 2], _berichte.Select(b => b.Minuten));
    }

    [Fact]
    public void Offene_Staende_enthalten_ungemeldete_Minuten_ohne_etwas_zu_aendern()
    {
        Abgleichen(Stelle("tab", Xqc, Abspielzustand.Spielt));
        Laufen(TimeSpan.FromSeconds(200));

        var offen = Assert.Single(_sitzungen.OffeneStaende());

        Assert.Equal(("s1", 3), (offen.SitzungsId, offen.Minuten));
        Assert.Equal([1], _berichte.Select(b => b.Minuten));
        Assert.Single(_sitzungen.OffeneStaende());
    }

    [Fact]
    public void Alle_beenden_schliesst_jede_Sitzung_mit_einem_letzten_Bericht()
    {
        Abgleichen(Stelle("a", Xqc, Abspielzustand.Spielt), Stelle("b", Papaplatte, Abspielzustand.Spielt));
        Laufen(TimeSpan.FromSeconds(100));

        var letzte = _sitzungen.AlleBeenden(_jetzt);

        Assert.Equal([("s1", 2), ("s2", 2)], letzte.Select(b => (b.SitzungsId, b.Minuten)).Order().ToList());
        Assert.Equal(0, _sitzungen.ZaehlendeStellen(_jetzt));
    }

    private static LiveStatus LiveStatusOffline() => LiveStatus.Offline(Xqc.Id);

    private void Abgleichen(params Abspielstelle[] stellen) => _berichte.AddRange(_sitzungen.Abgleichen(stellen, _jetzt));

    private void Vorstellen(TimeSpan dauer) => _jetzt += dauer;

    /// <summary>Lässt die Zeit im 30-Sekunden-Takt laufen, wie der Timer des Scrobblers.</summary>
    private void Laufen(TimeSpan dauer)
    {
        var ende = _jetzt + dauer;
        while (_jetzt < ende)
        {
            _jetzt = _jetzt + Takt > ende ? ende : _jetzt + Takt;
            _berichte.AddRange(_sitzungen.Takt(_jetzt));
        }
    }
}
