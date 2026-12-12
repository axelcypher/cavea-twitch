using Cavea.Core.Chat;
using Cavea.Core.Emotes;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Cavea.Core.Tests.Hilfen;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Twitch;

public sealed class TwitchDiensteRegistrierungTests
{
    [Fact]
    public async Task Alle_Dienste_lassen_sich_als_Singletons_aufloesen()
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
        Assert.Same(anbieter.GetRequiredService<IProfilbilder>(), anbieter.GetRequiredService<IProfilbilder>());
        Assert.NotNull(anbieter.GetRequiredService<IChatDienst>());
        Assert.NotNull(anbieter.GetRequiredService<IFluesterDienst>());
        Assert.NotNull(anbieter.GetRequiredService<ILiveStatusDienst>());
        Assert.NotNull(anbieter.GetRequiredService<IKanalAufloeser>());
        Assert.Equal(
            [EmoteQuelle.SiebenTv, EmoteQuelle.Bttv, EmoteQuelle.Ffz],
            anbieter.GetServices<IEmoteAnbieter>().Select(a => a.Quelle));
        Assert.NotNull(anbieter.GetRequiredService<IHttpClientFactory>().CreateClient(TwitchEndpunkte.HelixClient));
    }

    [Fact]
    public void Mehrfache_Registrierung_verdoppelt_nichts()
    {
        var dienste = new ServiceCollection().AddLogging().AddCaveaTwitch().AddCaveaTwitch();

        Assert.Equal(3, dienste.Count(d => d.ServiceType == typeof(IEmoteAnbieter)));
        Assert.Single(dienste, d => d.ServiceType == typeof(IChatDienst));

        using var anbieter = dienste.BuildServiceProvider();
        var client = anbieter.GetRequiredService<IHttpClientFactory>().CreateClient(TwitchEndpunkte.EmoteClient);
        // Version aus der Assembly, damit der Test nicht bei jedem Versionssprung bricht.
        var version = typeof(TwitchDiensteRegistrierung).Assembly.GetName().Version!.ToString(3);
        Assert.Equal($"Cavea/{version}", Assert.Single(client.DefaultRequestHeaders.UserAgent).ToString());
        Assert.Equal(TimeSpan.FromSeconds(15), client.Timeout);
    }
}
