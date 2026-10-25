using Cavea.App.Fluestern;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Chat;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cavea.App.Tests.Fluestern;

public sealed class FluesternViewModelTests : IDisposable
{
    private static readonly ChatNutzer Ich = Chatdaten.Nutzer("ich");
    private static readonly ChatNutzer Beta = Chatdaten.Nutzer("beta");
    private static readonly ChatNutzer Gamma = Chatdaten.Nutzer("gamma");

    private readonly IFluesterDienst _dienst = Substitute.For<IFluesterDienst>();
    private readonly FluesternViewModel _viewModel;

    public FluesternViewModelTests()
    {
        _viewModel = new FluesternViewModel(_dienst, new SofortUiThread(), NullLogger<FluesternViewModel>.Instance);
        _viewModel.Starten();
    }

    public void Dispose() => _viewModel.Dispose();

    [Fact]
    public void Eingehende_Whispers_landen_im_Gespraech_und_zaehlen_als_ungelesen()
    {
        Empfangen(Beta, Ich, "Hallo");
        Empfangen(Gamma, Ich, "Hey");
        Empfangen(Beta, Ich, "Bist du da?");

        Assert.Equal(["beta", "gamma"], _viewModel.Gespraeche.Select(g => g.Login));
        Assert.Equal(3, _viewModel.Ungelesen);
        Assert.Equal("3 ungelesene Flüsternachrichten", _viewModel.UngelesenText);
        Assert.Equal(2, _viewModel.Gespraeche[0].Ungelesen);
        Assert.Equal("Bist du da?", _viewModel.Gespraeche[0].Vorschau);
    }

    [Fact]
    public void Eigene_Nachrichten_gehoeren_zum_Partner_und_sind_nicht_ungelesen()
    {
        Empfangen(Ich, Beta, "Antwort", eigene: true);

        var gespraech = Assert.Single(_viewModel.Gespraeche);
        Assert.Equal("beta", gespraech.Login);
        Assert.Equal(0, _viewModel.Ungelesen);
        Assert.Equal("Du: Antwort", gespraech.Vorschau);
    }

    [Fact]
    public void Im_aktiven_Fenster_gilt_das_geoeffnete_Gespraech_als_gelesen()
    {
        Empfangen(Beta, Ich, "1");
        Empfangen(Gamma, Ich, "2");

        _viewModel.IstFensterAktiv = true;
        _viewModel.AktivesGespraech = _viewModel.Gespraeche.Single(g => g.Login == "beta");
        Empfangen(Beta, Ich, "3");

        Assert.Equal(0, _viewModel.AktivesGespraech.Ungelesen);
        Assert.Equal(1, _viewModel.Ungelesen);
    }

    [Fact]
    public async Task Senden_geht_an_den_Partner_und_leert_die_Eingabe()
    {
        _viewModel.GespraechOeffnen("@Beta", "Beta");
        _viewModel.Eingabe = " Moin ";

        await _viewModel.SendenCommand.ExecuteAsync(null);

        await _dienst.Received(1).SendenAsync("beta", "Moin", Arg.Any<CancellationToken>());
        Assert.Equal(string.Empty, _viewModel.Eingabe);
    }

    [Fact]
    public async Task Fehler_beim_Senden_wird_angezeigt()
    {
        _dienst.SendenAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new TwitchFehler("Flüstern ist für dein Konto gesperrt.")));
        _viewModel.GespraechOeffnen("beta", null);
        _viewModel.Eingabe = "Hallo";

        await _viewModel.SendenCommand.ExecuteAsync(null);

        Assert.Equal("Flüstern ist für dein Konto gesperrt.", _viewModel.Fehler);
        Assert.Equal("Hallo", _viewModel.Eingabe);
    }

    [Fact]
    public void Neues_Gespraech_ueber_den_Login()
    {
        _viewModel.NeuerPartner = "Gamma";

        _viewModel.NeuesGespraechCommand.Execute(null);

        Assert.Equal("gamma", _viewModel.AktivesGespraech!.Login);
        Assert.Equal(string.Empty, _viewModel.NeuerPartner);
    }

    [Fact]
    public void Zustand_des_Dienstes_wird_angezeigt()
    {
        _dienst.Zustand.Returns(VerbindungsZustand.WiederVerbinden);

        _dienst.ZustandGeaendert += Raise.Event();

        Assert.Equal("Verbindung verloren – neuer Versuch läuft …", _viewModel.ZustandText);
    }

    private void Empfangen(ChatNutzer von, ChatNutzer an, string text, bool eigene = false) =>
        _dienst.Empfangen += Raise.Event<EventHandler<Fluesternachricht>>(_dienst, new Fluesternachricht(Guid.NewGuid().ToString(), von, an, text, Chatdaten.Zeit, eigene));
}
