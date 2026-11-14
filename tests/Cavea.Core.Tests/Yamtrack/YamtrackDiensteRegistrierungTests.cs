using Cavea.Core.Ablage;
using Cavea.Core.Kanaele;
using Cavea.Core.Tests.Ablage;
using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Twitch;
using Cavea.Core.Yamtrack;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Yamtrack;

public sealed class YamtrackDiensteRegistrierungTests
{
    [Fact]
    public async Task Scrobbler_und_Client_lassen_sich_als_Singletons_aufloesen()
    {
        using var ablage = new TestAblage();
        var dienste = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddSingleton(ablage.Pfade)
            .AddSingleton(Substitute.For<IZugangsSpeicher>())
            .AddSingleton(Substitute.For<IYamtrackTokenSpeicher>())
            .AddSingleton(TestWerte.Einstellungen())
            .AddSingleton(Substitute.For<IKanalliste>())
            .AddCaveaTwitch()
            .AddCaveaYamtrack()
            .AddCaveaYamtrack();

        await using var anbieter = dienste.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.Same(anbieter.GetRequiredService<IYamtrackScrobbler>(), anbieter.GetRequiredService<IYamtrackScrobbler>());
        Assert.IsType<YamtrackClient>(anbieter.GetRequiredService<IYamtrackClient>());
        Assert.NotNull(anbieter.GetRequiredService<IHttpClientFactory>().CreateClient(YamtrackClient.HttpClientName));
        Assert.Single(dienste, d => d.ServiceType == typeof(IYamtrackScrobbler));
        Assert.Equal(YamtrackZustand.Aus, anbieter.GetRequiredService<IYamtrackScrobbler>().Status.Zustand);
    }

    [Fact]
    public void Pfade_fuer_Token_und_Warteschlange_liegen_im_Datenordner()
    {
        var pfade = new CaveaPfade("/daten", "/lokal");

        Assert.Equal(Path.GetFullPath("/daten/yamtrack.bin"), pfade.YamtrackTokenDatei);
        Assert.Equal(Path.GetFullPath("/daten/yamtrack-warteschlange.json"), pfade.YamtrackWarteschlangeDatei);
    }
}
