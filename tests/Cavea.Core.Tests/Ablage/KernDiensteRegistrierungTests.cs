using Cavea.Core;
using Cavea.Core.Ablage;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Core.Tracking;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cavea.Core.Tests.Ablage;

public sealed class KernDiensteRegistrierungTests
{
    [Fact]
    public void Registriert_alle_Kerndienste_als_Singletons()
    {
        using var anbieter = new ServiceCollection().AddLogging().AddCaveaKern().BuildServiceProvider(validateScopes: true);

        Assert.IsType<EinstellungsDienst>(anbieter.GetRequiredService<IEinstellungen>());
        Assert.IsType<Kanalliste>(anbieter.GetRequiredService<IKanalliste>());
        Assert.IsType<TrackingPlaner>(anbieter.GetRequiredService<ITrackingPlaner>());
        Assert.Same(TimeProvider.System, anbieter.GetRequiredService<TimeProvider>());
        Assert.Same(anbieter.GetRequiredService<IKanalliste>(), anbieter.GetRequiredService<IKanalliste>());
        Assert.Same(anbieter.GetRequiredService<CaveaPfade>(), anbieter.GetRequiredService<CaveaPfade>());
    }

    [Fact]
    public void Vorher_registrierte_Pfade_bleiben_erhalten()
    {
        var eigene = new CaveaPfade(Path.Combine(Path.GetTempPath(), "a"), Path.Combine(Path.GetTempPath(), "b"));
        var dienste = new ServiceCollection().AddLogging().AddSingleton(eigene);

        using var anbieter = dienste.AddCaveaKern().BuildServiceProvider();

        Assert.Same(eigene, anbieter.GetRequiredService<CaveaPfade>());
    }
}
