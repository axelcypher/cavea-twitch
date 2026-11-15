using Cavea.Core.Kanaele;
using Cavea.Core.Tests.Ablage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Cavea.Core.Tests.Kanaele;

public sealed class KanallisteTests : IDisposable
{
    private static readonly Kanal A = new("1", "alpha", "Alpha");
    private static readonly Kanal B = new("2", "beta", "Beta");
    private static readonly Kanal C = new("3", "gamma", "Gamma");

    private readonly TestAblage _ablage = new();
    private readonly FakeTimeProvider _zeit = new();

    public void Dispose() => _ablage.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ohne_Datei_ist_die_Liste_leer()
    {
        var liste = Liste();

        await liste.LadenAsync(Ct);

        Assert.Empty(liste.Eintraege);
    }

    [Fact]
    public async Task Hinzufuegen_haengt_ans_Ende_und_speichert()
    {
        var liste = Liste();
        var meldungen = 0;
        liste.Geaendert += (_, _) => meldungen++;

        await liste.HinzufuegenAsync(A, Ct);
        await liste.HinzufuegenAsync(B, Ct);

        Assert.Equal([A, B], liste.Eintraege);
        Assert.Equal(2, meldungen);
        Assert.Equal([A, B], await GeladenAsync());
    }

    [Fact]
    public async Task Bekannter_Kanal_wird_nicht_doppelt_aufgenommen()
    {
        var liste = await ListeMitAsync(A, B);
        var meldungen = 0;
        liste.Geaendert += (_, _) => meldungen++;

        await liste.HinzufuegenAsync(A, Ct);

        Assert.Equal([A, B], liste.Eintraege);
        Assert.Equal(0, meldungen);
    }

    [Fact]
    public async Task Bekannter_Kanal_mit_neuem_Login_wird_an_seiner_Stelle_aktualisiert()
    {
        var liste = await ListeMitAsync(A, B, C);
        var umbenannt = new Kanal(B.Id, "beta_neu", "BetaNeu");

        await liste.HinzufuegenAsync(umbenannt, Ct);

        Assert.Equal([A, umbenannt, C], liste.Eintraege);
        Assert.Equal([A, umbenannt, C], await GeladenAsync());
    }

    [Fact]
    public async Task Entfernen_nimmt_den_Kanal_heraus()
    {
        var liste = await ListeMitAsync(A, B, C);

        await liste.EntfernenAsync(B.Id, Ct);

        Assert.Equal([A, C], liste.Eintraege);
        Assert.Equal([A, C], await GeladenAsync());
    }

    [Fact]
    public async Task Entfernen_eines_unbekannten_Kanals_aendert_nichts()
    {
        var liste = await ListeMitAsync(A);
        var meldungen = 0;
        liste.Geaendert += (_, _) => meldungen++;

        await liste.EntfernenAsync("999", Ct);

        Assert.Equal([A], liste.Eintraege);
        Assert.Equal(0, meldungen);
    }

    [Theory]
    [InlineData("1", 2, "2,3,1")]
    [InlineData("3", 0, "3,1,2")]
    [InlineData("2", 0, "2,1,3")]
    [InlineData("1", -5, "1,2,3")]
    [InlineData("1", 99, "2,3,1")]
    [InlineData("3", int.MinValue, "3,1,2")]
    [InlineData("2", int.MaxValue, "1,3,2")]
    [InlineData("999", 0, "1,2,3")]
    public async Task Verschieben_beschneidet_die_Position(string kanalId, int position, string erwartet)
    {
        var liste = await ListeMitAsync(A, B, C);

        await liste.VerschiebenAsync(kanalId, position, Ct);

        Assert.Equal(erwartet, string.Join(',', liste.Eintraege.Select(k => k.Id)));
        Assert.Equal(erwartet, string.Join(',', (await GeladenAsync()).Select(k => k.Id)));
    }

    [Fact]
    public async Task Verschieben_an_die_eigene_Position_meldet_nichts()
    {
        var liste = await ListeMitAsync(A, B);
        var meldungen = 0;
        liste.Geaendert += (_, _) => meldungen++;

        await liste.VerschiebenAsync(B.Id, 1, Ct);

        Assert.Equal(0, meldungen);
    }

    [Fact]
    public async Task Eintraege_sind_ein_unveraenderlicher_Schnappschuss()
    {
        var liste = await ListeMitAsync(A);
        var vorher = liste.Eintraege;

        await liste.HinzufuegenAsync(B, Ct);

        Assert.Equal([A], vorher);
        Assert.Equal([A, B], liste.Eintraege);
    }

    [Fact]
    public async Task Laden_verwirft_ungueltige_und_doppelte_Eintraege()
    {
        Directory.CreateDirectory(_ablage.Pfade.DatenOrdner);
        await File.WriteAllTextAsync(_ablage.Pfade.KanallistenDatei, """
            {
              "version": 1,
              "kanaele": [
                { "id": "1", "login": "alpha", "anzeigename": "Alpha" },
                null,
                { "id": "", "login": "leer", "anzeigename": "Leer" },
                { "id": "2", "login": "beta" },
                { "id": "1", "login": "alpha_doppelt", "anzeigename": "Doppelt" },
                { "login": "ohne_id", "anzeigename": "Ohne" }
              ]
            }
            """, Ct);
        var liste = Liste();

        await liste.LadenAsync(Ct);

        Assert.Equal([A, new Kanal("2", "beta", "beta")], liste.Eintraege);
    }

    [Fact]
    public async Task Beschaedigte_Datei_ergibt_leere_Liste_und_eine_Sicherung()
    {
        Directory.CreateDirectory(_ablage.Pfade.DatenOrdner);
        await File.WriteAllTextAsync(_ablage.Pfade.KanallistenDatei, "[{ kaputt", Ct);
        var liste = Liste();

        await liste.LadenAsync(Ct);

        Assert.Empty(liste.Eintraege);
        Assert.Contains(_ablage.DatenDateien(), d => d.StartsWith("kanalliste.json.defekt-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Gleichzeitiges_Hinzufuegen_verliert_keinen_Kanal()
    {
        var liste = Liste();
        var kanaele = Enumerable.Range(1, 30).Select(i => new Kanal(i.ToString(System.Globalization.CultureInfo.InvariantCulture), $"k{i}", $"K{i}")).ToList();

        await Task.WhenAll(kanaele.Select(k => Task.Run(() => liste.HinzufuegenAsync(k, Ct), Ct)));

        Assert.Equal(30, liste.Eintraege.Count);
        Assert.Equal(kanaele.Select(k => k.Id).Order(StringComparer.Ordinal), liste.Eintraege.Select(k => k.Id).Order(StringComparer.Ordinal));
        Assert.Equal(liste.Eintraege, await GeladenAsync());
    }

    [Fact]
    public async Task Gescheitertes_Speichern_laesst_die_Liste_unveraendert()
    {
        var liste = await ListeMitAsync(A);
        File.Delete(_ablage.Pfade.KanallistenDatei);
        Directory.CreateDirectory(_ablage.Pfade.KanallistenDatei);

        await Assert.ThrowsAnyAsync<Exception>(() => liste.HinzufuegenAsync(B, Ct));

        Assert.Equal([A], liste.Eintraege);
    }

    [Fact]
    public async Task Freigabe_ist_mehrfach_moeglich_und_sperrt_weitere_Aenderungen()
    {
        var liste = await ListeMitAsync(A);

        liste.Dispose();
        liste.Dispose();

        Assert.Equal([A], liste.Eintraege);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => liste.HinzufuegenAsync(B, Ct));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => liste.LadenAsync(Ct));
    }

    [Fact]
    public async Task Fehlerhafter_Empfaenger_haelt_die_anderen_nicht_auf()
    {
        var liste = Liste();
        var spaeter = 0;
        liste.Geaendert += (_, _) => throw new InvalidOperationException("Test");
        liste.Geaendert += (_, _) => spaeter++;

        await liste.HinzufuegenAsync(A, Ct);

        Assert.Equal(1, spaeter);
        Assert.Equal([A], liste.Eintraege);
    }

    [Fact]
    public async Task Autostart_wird_gespeichert_und_wieder_geladen()
    {
        var liste = await ListeMitAsync(A, B, C);
        var meldungen = 0;
        liste.Geaendert += (_, _) => meldungen++;

        await liste.AutostartSetzenAsync(C.Id, true, Ct);
        await liste.AutostartSetzenAsync(A.Id, true, Ct);
        await liste.AutostartSetzenAsync(A.Id, true, Ct);

        Assert.Equal(2, meldungen);
        var neu = Liste();
        await neu.LadenAsync(Ct);
        Assert.Equal(["1", "3"], neu.Autostart.Order(StringComparer.Ordinal));
        Assert.Equal([A, B, C], neu.Eintraege);
    }

    [Fact]
    public async Task Autostart_ausschalten_und_Entfernen_nehmen_ihn_heraus()
    {
        var liste = await ListeMitAsync(A, B);
        await liste.AutostartSetzenAsync(A.Id, true, Ct);
        await liste.AutostartSetzenAsync(B.Id, true, Ct);

        await liste.AutostartSetzenAsync(A.Id, false, Ct);
        await liste.EntfernenAsync(B.Id, Ct);
        await liste.HinzufuegenAsync(B, Ct);

        // Wer neu hinzukommt, beginnt ohne Autostart, auch wenn er ihn früher hatte.
        Assert.Empty(liste.Autostart);
        var neu = Liste();
        await neu.LadenAsync(Ct);
        Assert.Empty(neu.Autostart);
    }

    [Fact]
    public async Task Autostart_fuer_einen_Kanal_ausserhalb_der_Liste_aendert_nichts()
    {
        var liste = await ListeMitAsync(A);
        var meldungen = 0;
        liste.Geaendert += (_, _) => meldungen++;

        await liste.AutostartSetzenAsync(B.Id, true, Ct);
        await liste.AutostartSetzenAsync(A.Id, false, Ct);

        Assert.Empty(liste.Autostart);
        Assert.Equal(0, meldungen);
    }

    [Fact]
    public async Task Beim_Laden_gilt_Autostart_nur_fuer_Kanaele_der_Liste_und_aeltere_Dateien_haben_keinen()
    {
        Directory.CreateDirectory(_ablage.Pfade.DatenOrdner);
        await File.WriteAllTextAsync(_ablage.Pfade.KanallistenDatei, """
            {
              "version": 1,
              "kanaele": [
                { "id": "1", "login": "alpha", "anzeigename": "Alpha" },
                { "id": "2", "login": "beta", "anzeigename": "Beta" }
              ],
              "autostart": ["2", "9", null, "2"]
            }
            """, Ct);
        var liste = Liste();
        await liste.LadenAsync(Ct);
        Assert.Equal(["2"], liste.Autostart);

        await File.WriteAllTextAsync(_ablage.Pfade.KanallistenDatei, """
            { "version": 1, "kanaele": [ { "id": "1", "login": "alpha", "anzeigename": "Alpha" } ] }
            """, Ct);
        await liste.LadenAsync(Ct);
        Assert.Equal([A], liste.Eintraege);
        Assert.Empty(liste.Autostart);
    }

    [Fact]
    public async Task Kanal_ohne_Id_ist_ungueltig()
    {
        var liste = Liste();

        await Assert.ThrowsAnyAsync<ArgumentException>(() => liste.HinzufuegenAsync(new Kanal("", "x", "X"), Ct));
    }

    private Kanalliste Liste() => new(_ablage.Pfade, NullLogger<Kanalliste>.Instance, _zeit);

    private async Task<Kanalliste> ListeMitAsync(params Kanal[] kanaele)
    {
        var liste = Liste();
        foreach (var kanal in kanaele)
            await liste.HinzufuegenAsync(kanal, Ct);
        return liste;
    }

    private async Task<IReadOnlyList<Kanal>> GeladenAsync()
    {
        var neu = Liste();
        await neu.LadenAsync(Ct);
        return neu.Eintraege;
    }
}
