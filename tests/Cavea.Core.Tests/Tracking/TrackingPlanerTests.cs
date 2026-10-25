using Cavea.Core.Tracking;
using Xunit;

namespace Cavea.Core.Tests.Tracking;

public sealed class TrackingPlanerTests
{
    private readonly TrackingPlaner _planer = new();

    /// <summary>
    /// Spalten: Beschreibung, offene Kanäle (Tab-Reihenfolge), Vordergrund, Vordergrund-Platz aktiv, Session-Vorrang,
    /// Rangfolge der Kanalliste, live laufende Kanäle, erwarteter Platz 1, erwarteter Platz 2.
    /// Listen sind kommagetrennt, „-“ steht für null.
    /// </summary>
    public static TheoryData<string, string, string, bool, string, string, string, string, string> Faelle => new()
    {
        // Kandidaten
        { "nichts offen", "", "-", true, "-", "a,b", "a,b", "-", "-" },
        { "offen, aber niemand live", "a,b", "a", true, "-", "a,b", "", "-", "-" },
        { "live, aber nicht offen", "a", "a", true, "-", "a,b", "b", "-", "-" },
        { "ein Kandidat", "a", "a", true, "-", "a", "a", "a", "-" },
        { "Kanal als Tab und Kachel zählt einmal", "a,a,b", "a", true, "-", "a,b", "a,b", "a", "b" },
        { "leere Kennungen zählen nicht", ",a,", "-", true, "-", "a", "a,", "a", "-" },

        // Platz 1: Vordergrund
        { "Vordergrund bekommt Platz 1", "a,b,c", "c", true, "-", "a,b,c", "a,b,c", "c", "a" },
        { "Vordergrund mit höchstem Rang", "a,b,c", "a", true, "-", "a,b,c", "a,b,c", "a", "b" },
        { "Vordergrund offline, Platz 1 nach Rangfolge", "a,b,c", "a", true, "-", "a,b,c", "b,c", "b", "c" },
        { "Vordergrund-Platz abgeschaltet", "a,b,c", "c", false, "-", "a,b,c", "a,b,c", "a", "b" },
        { "kein Vordergrund", "a,b", "-", true, "-", "b,a", "a,b", "b", "a" },
        { "Vordergrund außerhalb der Kanalliste", "x,a,b", "x", true, "-", "a,b", "a,b,x", "x", "a" },
        { "Vordergrund nicht unter den offenen", "a,b", "z", true, "-", "a,b", "a,b,z", "a", "b" },

        // Platz 1: Session-Vorrang
        { "Session-Vorrang schlägt Vordergrund", "a,b,c", "a", true, "-", "a,b,c", "a,b,c", "a", "b" },
        { "Session-Vorrang schlägt Vordergrund und Rang", "a,b,c", "a", true, "c", "a,b,c", "a,b,c", "c", "a" },
        { "Session-Vorrang gilt auch ohne Vordergrund-Platz", "a,b,c", "a", false, "b", "a,b,c", "a,b,c", "b", "a" },
        { "Session-Vorrang offline wird übergangen", "a,b,c", "c", true, "b", "a,b,c", "a,c", "c", "a" },
        { "Session-Vorrang nicht offen wird übergangen", "a,b", "b", true, "z", "a,b", "a,b,z", "b", "a" },
        { "Session-Vorrang gleich Vordergrund", "a,b", "b", true, "b", "a,b", "a,b", "b", "a" },
        { "Session-Vorrang außerhalb der Kanalliste", "x,a", "a", true, "x", "a", "a,x", "x", "a" },

        // Rangfolge
        { "Kanalliste vor Tab-Reihenfolge", "c,b,a", "-", false, "-", "a,b,c", "a,b,c", "a", "b" },
        { "Listenkanäle vor Kanälen außerhalb", "y,x,a", "-", false, "-", "a", "a,x,y", "a", "y" },
        { "außerhalb der Liste in Tab-Reihenfolge", "y,x", "-", false, "-", "a,b", "x,y", "y", "x" },
        { "Platz 2 überspringt Platz-1-Kanal", "a,b,c", "b", true, "-", "b,a,c", "a,b,c", "b", "a" },
        { "Rangfolge mit nicht offenen Kanälen", "c,d", "-", true, "-", "a,b,c,d", "a,b,c,d", "c", "d" },
        { "Rangfolge mit offline Kanälen", "a,b,c", "-", true, "-", "a,b,c", "c,b", "b", "c" },
        { "doppelte Rangfolge-Einträge", "a,b", "-", true, "-", "b,b,a", "a,b", "b", "a" },
        { "leere Rangfolge", "c,a,b", "-", true, "-", "", "a,b,c", "c", "a" },
        { "Vordergrund an Rang 3 von 4", "a,b,c,d", "c", true, "-", "d,a,c,b", "a,b,c,d", "c", "d" },
    };

    [Theory]
    [MemberData(nameof(Faelle))]
    public void Verteilt_die_Plaetze_nach_CONTEXT(
        string beschreibung, string offen, string vordergrund, bool vordergrundAktiv, string vorrang,
        string rangfolge, string live, string platz1, string platz2)
    {
        var lage = new TrackingLage(Liste(offen), Wert(vordergrund), vordergrundAktiv, Wert(vorrang), Liste(rangfolge), Liste(live).ToHashSet(StringComparer.Ordinal));

        var zuteilung = _planer.Planen(lage);

        Assert.True(
            Wert(platz1) == zuteilung.Platz1 && Wert(platz2) == zuteilung.Platz2,
            $"{beschreibung}: erwartet ({platz1}, {platz2}), erhalten ({zuteilung.Platz1 ?? "-"}, {zuteilung.Platz2 ?? "-"})");
    }

    [Fact]
    public void Ohne_Kandidaten_ist_die_Zuteilung_Leer()
    {
        var zuteilung = _planer.Planen(new TrackingLage([], null, true, null, [], new HashSet<string>()));

        Assert.Same(TrackingZuteilung.Leer, zuteilung);
    }

    [Fact]
    public void Lage_ist_Pflicht()
    {
        Assert.Throws<ArgumentNullException>(() => _planer.Planen(null!));
    }

    [Fact]
    public void Zufaellige_Lagen_halten_die_Grundregeln_ein()
    {
        var zufall = new Random(4711);
        string[] kanaele = ["a", "b", "c", "d", "e", "f"];
        for (var durchlauf = 0; durchlauf < 2000; durchlauf++)
        {
            var offen = Auswahl(zufall, kanaele, mitDuplikaten: true);
            var live = Auswahl(zufall, kanaele, mitDuplikaten: false).ToHashSet(StringComparer.Ordinal);
            var rangfolge = Auswahl(zufall, kanaele, mitDuplikaten: false);
            var vordergrund = zufall.Next(3) == 0 ? null : kanaele[zufall.Next(kanaele.Length)];
            var vorrang = zufall.Next(3) == 0 ? kanaele[zufall.Next(kanaele.Length)] : null;
            var lage = new TrackingLage(offen, vordergrund, zufall.Next(2) == 0, vorrang, rangfolge, live);

            var zuteilung = _planer.Planen(lage);

            var kandidaten = offen.Where(live.Contains).Distinct().ToList();
            Assert.Equal(Math.Min(kandidaten.Count, 2), zuteilung.Kanaele.Count());
            Assert.All(zuteilung.Kanaele, k => Assert.Contains(k, kandidaten));
            Assert.Equal(zuteilung.Kanaele.Count(), zuteilung.Kanaele.Distinct().Count());
            if (vorrang is not null && kandidaten.Contains(vorrang))
                Assert.Equal(vorrang, zuteilung.Platz1);
            else if (lage.VordergrundPlatzAktiv && vordergrund is not null && kandidaten.Contains(vordergrund))
                Assert.Equal(vordergrund, zuteilung.Platz1);
        }
    }

    private static List<string> Auswahl(Random zufall, string[] kanaele, bool mitDuplikaten)
    {
        var anzahl = zufall.Next(kanaele.Length + 1);
        var auswahl = new List<string>();
        for (var i = 0; i < anzahl; i++)
        {
            var kanal = kanaele[zufall.Next(kanaele.Length)];
            if (mitDuplikaten || !auswahl.Contains(kanal))
                auswahl.Add(kanal);
        }

        return auswahl;
    }

    private static List<string> Liste(string text) =>
        text.Length == 0 ? [] : [.. text.Split(',')];

    private static string? Wert(string text) => text == "-" ? null : text;
}
