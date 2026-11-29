using System.Net.Http;
using Cavea.App.Infrastruktur;
using Cavea.App.Start;
using Cavea.App.Streams;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Cavea.App.Tests.Start;

public sealed class KanalStarterTests
{
    private static readonly Kanal Papaplatte = new("1", "papaplatte", "Papaplatte");

    private readonly IKanalAufloeser _aufloeser = Substitute.For<IKanalAufloeser>();
    private readonly IKanalOeffner _oeffner = Substitute.For<IKanalOeffner>();
    private readonly IDialogDienst _dialoge = Substitute.For<IDialogDienst>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ein_Kanal_der_Kanalliste_oeffnet_ohne_Twitch_zu_fragen()
    {
        var starter = Starter(new FakeKanalliste(Papaplatte));

        await starter.OeffnenAsync("papaplatte", Ct);

        _oeffner.Received(1).Oeffnen(Papaplatte);
        await _aufloeser.DidNotReceiveWithAnyArgs().AufloesenAsync(default!, default);
    }

    [Fact]
    public async Task Ein_anderer_Kanal_wird_aufgeloest()
    {
        var gronkh = new Kanal("2", "gronkh", "GRONKH");
        _aufloeser.AufloesenAsync("gronkh", Arg.Any<CancellationToken>()).Returns(gronkh);

        await Starter(new FakeKanalliste(Papaplatte)).OeffnenAsync("gronkh", Ct);

        _oeffner.Received(1).Oeffnen(gronkh);
        _dialoge.DidNotReceiveWithAnyArgs().Fehler(default!, default!);
    }

    [Fact]
    public async Task Einen_unbekannten_Kanal_meldet_ein_Fehlerdialog()
    {
        _aufloeser.AufloesenAsync("gibtsnicht", Arg.Any<CancellationToken>()).Returns((Kanal?)null);

        await Starter(new FakeKanalliste()).OeffnenAsync("gibtsnicht", Ct);

        _oeffner.DidNotReceiveWithAnyArgs().Oeffnen(default!);
        _dialoge.Received(1).Fehler("Kanal öffnen", Arg.Is<string>(m => m.Contains("gibtsnicht", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Ein_Twitch_Fehler_landet_im_Fehlerdialog()
    {
        _aufloeser.AufloesenAsync("gronkh", Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("kein Netz"));

        await Starter(new FakeKanalliste()).OeffnenAsync("gronkh", Ct);

        _oeffner.DidNotReceiveWithAnyArgs().Oeffnen(default!);
        _dialoge.Received(1).Fehler("Kanal öffnen", Arg.Is<string>(m => m.Contains("gronkh", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Beim_Beenden_passiert_nichts_mehr()
    {
        using var abbruch = new CancellationTokenSource();
        _aufloeser.AufloesenAsync("gronkh", Arg.Any<CancellationToken>()).Returns(_ =>
        {
            abbruch.Cancel();
            return Task.FromException<Kanal?>(new OperationCanceledException(abbruch.Token));
        });

        await Starter(new FakeKanalliste()).OeffnenAsync("gronkh", abbruch.Token);

        _oeffner.DidNotReceiveWithAnyArgs().Oeffnen(default!);
        _dialoge.DidNotReceiveWithAnyArgs().Fehler(default!, default!);
    }

    private KanalStarter Starter(IKanalliste kanalliste) =>
        new(kanalliste, _aufloeser, _oeffner, _dialoge, NullLogger<KanalStarter>.Instance);
}
