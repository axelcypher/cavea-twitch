using System.ComponentModel;
using Cavea.App.Infrastruktur;
using Cavea.App.Konfiguration;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Einstellungen;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cavea.App.Tests.Konfiguration;

public sealed class ZugangsdatenViewModelTests
{
    private readonly FakeEinstellungen _einstellungen = new(new Einstellungen { YamtrackAktiv = true });
    private readonly IAnmeldedaten _anmeldedaten = Substitute.For<IAnmeldedaten>();
    private readonly IAnmeldedatenSchreiber _schreiber = Substitute.For<IAnmeldedatenSchreiber>();
    private readonly IDialogDienst _dialoge = Substitute.For<IDialogDienst>();

    [Fact]
    public void Zeilen_folgen_der_App_Liste_mit_Zustand_aber_ohne_Werte()
    {
        _anmeldedaten.Vorhanden("apps/server/yamtrack/api-cavea/URL").Returns(true);
        _anmeldedaten.Vorhanden("cavea/twitch/clientid").Returns(true);

        var viewModel = ViewModel();

        Assert.Equal(
            ["apps/server/yamtrack/api-cavea/TOKEN", "apps/server/yamtrack/api-cavea/URL", "apps/windows/cavea/oauth/CLIENT_ID", "latinum/github/releases"],
            viewModel.Zeilen.Select(z => z.TresorName));
        var adresse = viewModel.Zeilen[1];
        Assert.Equal(("Yamtrack: Adresse der Instanz", "apps/server/yamtrack/api-cavea#URL", true, "Vorhanden", null), (adresse.Zweck, adresse.Quelle, adresse.Vorhanden, adresse.ZustandText, adresse.Hinweis));

        var token = viewModel.Zeilen[0];
        Assert.Equal("Fehlt", token.ZustandText);
        Assert.Equal(ZugangsdatenViewModel.FehltText("apps/server/yamtrack/api-cavea/TOKEN", "apps/server/yamtrack/api-cavea#TOKEN"), token.Hinweis);
        Assert.Contains("Castellan legt ihn aus Vault an (apps/server/yamtrack/api-cavea#TOKEN)", token.Hinweis, StringComparison.Ordinal);

        // Der alte Name gilt ersatzweise; die Zeile sagt es.
        Assert.Contains("cavea/twitch/clientid", viewModel.Zeilen[2].Hinweis, StringComparison.Ordinal);
        _anmeldedaten.DidNotReceiveWithAnyArgs().Lesen(default!);
    }

    [Fact]
    public void Den_Ersatz_ueber_den_alten_Namen_nennt_die_Zeile_nur_wie_ihn_Cavea_auch_liest()
    {
        _anmeldedaten.Vorhanden("cavea/twitch/clientid").Returns(true);

        // Eigener Pfad: kein Ersatz, also der einheitliche Text zum fehlenden Eintrag.
        var eigener = new ZugangsdatenViewModel(
            new FakeEinstellungen(new Einstellungen { TwitchClientIdVerweis = "vault:secret/twitch#ID" }), _anmeldedaten, _schreiber, _dialoge, NullLogger.Instance);
        Assert.Equal(Zugangstexte.Fehlt("secret/twitch/ID", "secret/twitch#ID"), eigener.Zeilen.Single(z => z.TresorName == "secret/twitch/ID").Hinweis);

        // vault: genau auf den Standardpfad gilt als Standard, beim Lesen wie hier.
        var standard = new ZugangsdatenViewModel(
            new FakeEinstellungen(new Einstellungen { TwitchClientIdVerweis = "vault:apps/windows/cavea/oauth#CLIENT_ID" }), _anmeldedaten, _schreiber, _dialoge, NullLogger.Instance);
        Assert.Contains("cavea/twitch/clientid", standard.Zeilen.Single(z => z.TresorName == "apps/windows/cavea/oauth/CLIENT_ID").Hinweis, StringComparison.Ordinal);

        // Ebenso der Standard-Eintrag als credman:-Name.
        var credman = new ZugangsdatenViewModel(
            new FakeEinstellungen(new Einstellungen { TwitchClientIdVerweis = "credman:apps/windows/cavea/oauth/CLIENT_ID" }), _anmeldedaten, _schreiber, _dialoge, NullLogger.Instance);
        Assert.Contains("cavea/twitch/clientid", credman.Zeilen.Single(z => z.TresorName == "apps/windows/cavea/oauth/CLIENT_ID").Hinweis, StringComparison.Ordinal);
    }

    [Fact]
    public void Ein_credman_Name_nach_der_Namensregel_steht_mit_Quelle_in_der_Uebersicht_andere_nicht()
    {
        var viewModel = new ZugangsdatenViewModel(
            new FakeEinstellungen(new Einstellungen
            {
                YamtrackAktiv = true,
                YamtrackAdresseVerweis = "credman:mein/adresse",
                YamtrackTokenVerweis = "credman:apps/server/yamtrack/zweite/TOKEN",
            }),
            _anmeldedaten, _schreiber, _dialoge, NullLogger.Instance);

        var zeile = viewModel.Zeilen.Single(z => z.TresorName == "apps/server/yamtrack/zweite/TOKEN");
        Assert.Equal(("apps/server/yamtrack/zweite#TOKEN", Zugangstexte.Fehlt("apps/server/yamtrack/zweite/TOKEN", "apps/server/yamtrack/zweite#TOKEN")), (zeile.Quelle, zeile.Hinweis));
        Assert.DoesNotContain(viewModel.Zeilen, z => z.TresorName == "mein/adresse");
    }

    [Fact]
    public async Task Neu_pruefen_liest_Zustaende_und_Liste_neu()
    {
        var viewModel = ViewModel();
        Assert.All(viewModel.Zeilen, z => Assert.False(z.Vorhanden));

        _anmeldedaten.Vorhanden(Arg.Any<string>()).Returns(true);
        await _einstellungen.AendernAsync(e => e with { YamtrackAktiv = false }, CancellationToken.None);
        viewModel.NeuPruefenCommand.Execute(null);

        Assert.Equal(["apps/windows/cavea/oauth/CLIENT_ID", "latinum/github/releases"], viewModel.Zeilen.Select(z => z.TresorName));
        Assert.All(viewModel.Zeilen, z => Assert.True(z.Vorhanden));
    }

    [Fact]
    public void Wert_speichern_schreibt_den_Eintrag_und_prueft_danach_neu()
    {
        // Erst fehlt der Eintrag, nach dem Speichern ist er da.
        _anmeldedaten.Vorhanden("apps/server/yamtrack/api-cavea/TOKEN").Returns(false, true);
        var viewModel = ViewModel();
        var zeile = viewModel.Zeilen.Single(z => z.TresorName == "apps/server/yamtrack/api-cavea/TOKEN");
        Assert.False(zeile.Vorhanden);
        _dialoge.WertAbfragen(Arg.Any<string>(), Arg.Any<string>()).Returns("  geheim \r\n");

        viewModel.WertSpeichernCommand.Execute(zeile);

        _schreiber.Received(1).Schreiben("apps/server/yamtrack/api-cavea/TOKEN", "geheim");
        Assert.True(viewModel.Zeilen.Single(z => z.TresorName == zeile.TresorName).Vorhanden);
        Assert.False(viewModel.MeldungIstFehler);
        Assert.Contains("nächsten Start", viewModel.Meldung, StringComparison.Ordinal);
        Assert.DoesNotContain("geheim", viewModel.Meldung, StringComparison.Ordinal);
    }

    [Fact]
    public void Das_Update_Token_wirkt_ab_der_naechsten_Pruefung()
    {
        var viewModel = ViewModel();
        _dialoge.WertAbfragen(Arg.Any<string>(), Arg.Any<string>()).Returns("token");

        viewModel.WertSpeichernCommand.Execute(viewModel.Zeilen.Single(z => z.TresorName == "latinum/github/releases"));

        _schreiber.Received(1).Schreiben("latinum/github/releases", "token");
        Assert.Contains("nächsten Prüfung", viewModel.Meldung, StringComparison.Ordinal);
    }

    [Fact]
    public void Abbrechen_schreibt_nichts()
    {
        var viewModel = ViewModel();
        _dialoge.WertAbfragen(Arg.Any<string>(), Arg.Any<string>()).Returns((string?)null);

        viewModel.WertSpeichernCommand.Execute(viewModel.Zeilen[0]);

        _schreiber.DidNotReceiveWithAnyArgs().Schreiben(default!, default!);
        Assert.Null(viewModel.Meldung);
    }

    [Fact]
    public void Namen_ausserhalb_der_eigenen_Liste_werden_nie_geschrieben()
    {
        var viewModel = ViewModel();
        var fremd = new ZugangsdatenZeile("Fremd", "scry/vault/secretid", "apps/x#Y", false, null);

        viewModel.WertSpeichernCommand.Execute(fremd);

        _dialoge.DidNotReceiveWithAnyArgs().WertAbfragen(default!, default!);
        _schreiber.DidNotReceiveWithAnyArgs().Schreiben(default!, default!);
        Assert.True(viewModel.MeldungIstFehler);
    }

    [Fact]
    public void Ein_Fehler_von_Windows_wird_gemeldet_ohne_Wert()
    {
        var viewModel = ViewModel();
        _dialoge.WertAbfragen(Arg.Any<string>(), Arg.Any<string>()).Returns("geheim");
        _schreiber.When(s => s.Schreiben(Arg.Any<string>(), Arg.Any<string>())).Do(_ => throw new Win32Exception(5, "Zugriff verweigert"));

        viewModel.WertSpeichernCommand.Execute(viewModel.Zeilen[0]);

        Assert.True(viewModel.MeldungIstFehler);
        Assert.Contains("ließ sich nicht speichern", viewModel.Meldung, StringComparison.Ordinal);
        Assert.DoesNotContain("geheim", viewModel.Meldung, StringComparison.Ordinal);
    }

    private ZugangsdatenViewModel ViewModel() =>
        new(_einstellungen, _anmeldedaten, _schreiber, _dialoge, NullLogger.Instance);
}
