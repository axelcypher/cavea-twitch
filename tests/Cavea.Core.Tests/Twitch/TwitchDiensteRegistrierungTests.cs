using Cavea.Core.Chat;
using Cavea.Core.Emotes;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Cavea.Core.Tests.Twitch.Hilfen;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Twitch;

public sealed class TwitchDiensteRegistrierungTests
{
    [Fact]
    public async Task AlleDiensteLassenSichAlsSingletonsAufloesen()
    {
        var dienste = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddSingleton(Substitute.For<IZugangsSpeicher>())
            .AddSingleton(TestWerte.Einstellungen())
            .AddSingleton(Substitute.For<IKanalliste>())
            .AddCaveaTwitch();

        await using var anbieter = dienste.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.Same(anbieter.GetRequiredService<ITwitchAnmeldung>(), anbieter.GetRequiredService<ITwitchAnmeldung>());
        Assert.NotNull(anbieter.GetRequiredService<IHelixClient>());
        Assert.NotNull(anbieter.GetRequiredService<IChatDienst>());
        Assert.NotNull(anbieter.GetRequiredService<IFluesterDienst>());
        Assert.NotNull(anbieter.GetRequiredService<ILiveStatusDienst>());
        Assert.NotNull(anbieter.GetRequiredService<IKanalAufloeser>());
        Assert.Equal(
            [EmoteQuelle.SiebenTv, EmoteQuelle.Bttv, EmoteQuelle.Ffz],
            anbieter.GetServices<IEmoteAnbieter>().Select(a => a.Quelle));
        Assert.NotNull(anbieter.GetRequiredService<IHttpClientFactory>().CreateClient(TwitchAdressen.HelixClient));
    }

    [Fact]
    public void MehrfacheRegistrierungVerdoppeltNichts()
    {
        var dienste = new ServiceCollection().AddLogging().AddCaveaTwitch().AddCaveaTwitch();

        Assert.Equal(3, dienste.Count(d => d.ServiceType == typeof(IEmoteAnbieter)));
        Assert.Single(dienste, d => d.ServiceType == typeof(IChatDienst));

        using var anbieter = dienste.BuildServiceProvider();
        var client = anbieter.GetRequiredService<IHttpClientFactory>().CreateClient(TwitchAdressen.EmoteClient);
        Assert.Equal("Cavea/0.1.0", Assert.Single(client.DefaultRequestHeaders.UserAgent).ToString());
        Assert.Equal(TimeSpan.FromSeconds(15), client.Timeout);
    }
}
