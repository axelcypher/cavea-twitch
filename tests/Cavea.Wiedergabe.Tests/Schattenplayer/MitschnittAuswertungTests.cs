using System.Text;
using System.Text.Json;
using Cavea.Wiedergabe.Schattenplayer;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Schattenplayer;

/// <summary>
/// Grundlage ist ein echtes minute-watched aus dem Prototyp-Mitschnitt (Geräte- und Sitzungskennungen anonymisiert),
/// verpackt in DevTools-Meldungen im Format von <c>Network.requestWillBeSent</c> bzw. der Antwort von
/// <c>Network.getRequestPostData</c>.
/// </summary>
public sealed class MitschnittAuswertungTests
{
    private const string Nooreax = "172312401";

    [Fact]
    public void PostData_als_Formularfeld_mit_Base64_zaehlt_fuer_den_eigenen_Kanal()
    {
        var anfrage = MitschnittAuswertung.PostAnfrageLesen(Testdatei("cdp-requestWillBeSent-postData.json"));

        Assert.NotNull(anfrage);
        Assert.Equal("8840.1201", anfrage.AnfrageId);
        Assert.StartsWith("data=", anfrage.Rumpf, StringComparison.Ordinal);
        Assert.False(anfrage.RumpfNachladbar);
        var minuten = MitschnittAuswertung.MinutenAuswerten(anfrage.Rumpf!, Nooreax);
        Assert.Equal([new MinuteWatched(Nooreax, "site", 1, false)], minuten.Eigene);
        Assert.Empty(minuten.Fremde);
    }

    [Fact]
    public void PostDataEntries_in_Base64_ergeben_denselben_Rumpf_wie_postData()
    {
        var alsText = MitschnittAuswertung.PostAnfrageLesen(Testdatei("cdp-requestWillBeSent-postData.json"));
        var alsTeile = MitschnittAuswertung.PostAnfrageLesen(Testdatei("cdp-requestWillBeSent-postDataEntries.json"));

        Assert.NotNull(alsTeile);
        Assert.Equal(alsText!.Rumpf, alsTeile.Rumpf);
        Assert.Single(MitschnittAuswertung.MinutenAuswerten(alsTeile.Rumpf!, Nooreax).Eigene);
    }

    [Fact]
    public void Fremde_channel_id_wird_uebergangen()
    {
        var anfrage = MitschnittAuswertung.PostAnfrageLesen(Testdatei("cdp-requestWillBeSent-fremder-kanal.json"));

        var minuten = MitschnittAuswertung.MinutenAuswerten(anfrage!.Rumpf!, Nooreax);

        Assert.Empty(minuten.Eigene);
        Assert.Equal([new MinuteWatched("99999999", "embed", 1, false)], minuten.Fremde);
    }

    [Fact]
    public void Gemischte_Ereignisse_werden_nach_Kanal_getrennt()
    {
        var eigenes = File.ReadAllText(Pfad("spade-minute-watched.json")).Trim();
        var fremdes = eigenes.Replace("\"channel_id\": \"172312401\"", "\"channel_id\": \"5\"", StringComparison.Ordinal);
        var ohneKanal = """{"event":"minute-watched","properties":{"minutes_logged":2}}""";
        var rumpf = Convert.ToBase64String(Encoding.UTF8.GetBytes($"[{fremdes},{eigenes},{ohneKanal},{{\"event\":\"video-play\"}}]"));

        var minuten = MitschnittAuswertung.MinutenAuswerten(rumpf, Nooreax);

        Assert.Equal([Nooreax], minuten.Eigene.Select(m => m.KanalId));
        Assert.Equal(["5", null], minuten.Fremde.Select(m => m.KanalId));
    }

    [Fact]
    public void Base64_Variante_von_Spade_ohne_Formularfeld()
    {
        var liste = $"[{File.ReadAllText(Pfad("spade-minute-watched.json")).Trim()}]";
        var rumpf = Convert.ToBase64String(Encoding.UTF8.GetBytes(liste));

        var minuten = MitschnittAuswertung.MinutenAuswerten(rumpf, Nooreax);

        Assert.Single(minuten.Eigene);
    }

    [Fact]
    public void Doppelmeldung_derselben_Anfrage_zaehlt_einmal()
    {
        var gesehen = new HashSet<string>(StringComparer.Ordinal);
        var reihenfolge = new Queue<string>();
        string[] meldungen =
        [
            Testdatei("cdp-requestWillBeSent-postData.json"),
            Testdatei("cdp-requestWillBeSent-postData.json"),
            Testdatei("cdp-requestWillBeSent-postDataEntries.json"),
            Testdatei("cdp-requestWillBeSent-fremder-kanal.json"),
            Testdatei("cdp-requestWillBeSent-get.json"),
        ];

        var gezaehlt = 0;
        foreach (var meldung in meldungen)
        {
            // Wie TrackingMitschnitt.AnfrageGesehen: lesen, Doppelte aussortieren, auswerten.
            var anfrage = MitschnittAuswertung.PostAnfrageLesen(meldung);
            if (anfrage?.Rumpf is null || !MitschnittAuswertung.NeuGesehen(anfrage.AnfrageId, gesehen, reihenfolge, 512))
                continue;
            gezaehlt += MitschnittAuswertung.MinutenAuswerten(anfrage.Rumpf, Nooreax).Eigene.Count;
        }

        Assert.Equal(2, gezaehlt);
        Assert.Equal(["8840.1201", "8840.1202", "8840.1203"], reihenfolge);
    }

    [Fact]
    public void Gemerkte_Anfragen_sind_begrenzt()
    {
        var gesehen = new HashSet<string>(StringComparer.Ordinal);
        var reihenfolge = new Queue<string>();

        Assert.True(MitschnittAuswertung.NeuGesehen("a", gesehen, reihenfolge, 2));
        Assert.True(MitschnittAuswertung.NeuGesehen("b", gesehen, reihenfolge, 2));
        Assert.False(MitschnittAuswertung.NeuGesehen("a", gesehen, reihenfolge, 2));
        Assert.True(MitschnittAuswertung.NeuGesehen("c", gesehen, reihenfolge, 2));

        Assert.Equal(["b", "c"], reihenfolge);
        Assert.Equal(["b", "c"], gesehen.Order(StringComparer.Ordinal));
        Assert.True(MitschnittAuswertung.NeuGesehen("a", gesehen, reihenfolge, 2));
    }

    [Fact]
    public void Fehlender_Rumpf_ist_nachzuladen_und_die_Antwort_wird_dekodiert()
    {
        var anfrage = MitschnittAuswertung.PostAnfrageLesen(Testdatei("cdp-requestWillBeSent-nachladen.json"));

        Assert.NotNull(anfrage);
        Assert.Null(anfrage.Rumpf);
        Assert.True(anfrage.RumpfNachladbar);
        var rumpf = MitschnittAuswertung.NachgeladenerRumpf(Testdatei("cdp-getRequestPostData.json"));
        Assert.Equal(MitschnittAuswertung.PostAnfrageLesen(Testdatei("cdp-requestWillBeSent-postData.json"))!.Rumpf, rumpf);
        Assert.Single(MitschnittAuswertung.MinutenAuswerten(rumpf!, Nooreax).Eigene);
    }

    [Theory]
    [InlineData("""{"postData":"data=abc"}""", "data=abc")]
    [InlineData("""{"postData":"ZGF0YT1hYmM=","base64Encoded":true}""", "data=abc")]
    [InlineData("""{"postData":"!!!","base64Encoded":true}""", null)]
    [InlineData("""{"error":"No resource with given identifier found"}""", null)]
    [InlineData("kein json", null)]
    public void Nachgeladene_Antworten(string antwort, string? rumpf)
    {
        Assert.Equal(rumpf, MitschnittAuswertung.NachgeladenerRumpf(antwort));
    }

    [Fact]
    public void GET_Anfragen_zaehlen_nicht()
    {
        Assert.Null(MitschnittAuswertung.PostAnfrageLesen(Testdatei("cdp-requestWillBeSent-get.json")));
    }

    [Theory]
    [InlineData("kein json")]
    [InlineData("[]")]
    [InlineData("""{"request":{"method":"POST"}}""")]
    [InlineData("""{"requestId":"","request":{"method":"POST"}}""")]
    [InlineData("""{"requestId":1,"request":{"method":"POST"}}""")]
    [InlineData("""{"requestId":"1","request":"POST"}""")]
    public void Unvollstaendige_Meldungen_werden_uebergangen(string meldung)
    {
        Assert.Null(MitschnittAuswertung.PostAnfrageLesen(meldung));
    }

    [Fact]
    public void Ungueltiges_Base64_in_postDataEntries_ergibt_keinen_Rumpf()
    {
        using var dokument = JsonDocument.Parse("""{"postDataEntries":[{"bytes":"!!!"}]}""");

        Assert.Null(MitschnittAuswertung.Rumpf(dokument.RootElement));
    }

    [Fact]
    public void Rumpf_ohne_Tracking_Ereignisse_ergibt_nichts()
    {
        Assert.Same(MinutenAuswertung.Keine, MitschnittAuswertung.MinutenAuswerten("""[{"operationName":"Chat"}]""", Nooreax));
    }

    private static string Pfad(string name) => Path.Combine(AppContext.BaseDirectory, "Testdaten", name);

    private static string Testdatei(string name) => File.ReadAllText(Pfad(name));
}
