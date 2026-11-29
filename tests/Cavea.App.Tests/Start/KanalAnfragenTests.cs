using Cavea.App.Start;

namespace Cavea.App.Tests.Start;

public sealed class KanalAnfragenTests
{
    [Fact]
    public void Vor_der_Bereitschaft_wird_gesammelt_danach_in_Reihenfolge_durchgereicht()
    {
        var anfragen = new KanalAnfragen();
        var geoeffnet = new List<string>();

        anfragen.Anfragen("papaplatte");
        anfragen.Anfragen("gronkh");
        anfragen.Anfragen("papaplatte");
        Assert.Equal(2, anfragen.AnzahlWartend);
        Assert.Empty(geoeffnet);

        anfragen.Bereit(geoeffnet.Add);
        anfragen.Anfragen("trymacs");

        Assert.Equal(["papaplatte", "gronkh", "trymacs"], geoeffnet);
        Assert.Equal(0, anfragen.AnzahlWartend);
    }

    [Fact]
    public void Nach_der_Bereitschaft_geht_auch_ein_doppelter_Kanal_durch()
    {
        // Ein zweites Anfragen holt den offenen Tab wieder nach vorne.
        var anfragen = new KanalAnfragen();
        var geoeffnet = new List<string>();
        anfragen.Bereit(geoeffnet.Add);

        anfragen.Anfragen("papaplatte");
        anfragen.Anfragen("papaplatte");

        Assert.Equal(["papaplatte", "papaplatte"], geoeffnet);
    }

    [Fact]
    public void Bis_zur_Bereitschaft_bleiben_hoechstens_zehn_liegen()
    {
        var anfragen = new KanalAnfragen();
        for (var i = 0; i < KanalAnfragen.MaxWartend + 5; i++)
            anfragen.Anfragen($"kanal{i}");

        Assert.Equal(KanalAnfragen.MaxWartend, anfragen.AnzahlWartend);
    }

    [Fact]
    public void Gleichzeitige_Anfragen_gehen_nicht_verloren()
    {
        var anfragen = new KanalAnfragen();
        var geoeffnet = new System.Collections.Concurrent.ConcurrentBag<string>();
        anfragen.Bereit(geoeffnet.Add);

        Parallel.For(0, 200, i => anfragen.Anfragen($"kanal{i}"));

        Assert.Equal(200, geoeffnet.Distinct().Count());
    }
}
