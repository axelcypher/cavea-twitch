using Cavea.Core;
using Cavea.Core.Ablage;
using Cavea.Wiedergabe.Schattenplayer;
using Cavea.Wiedergabe.Stream;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cavea.Wiedergabe.Tests;

public sealed class WiedergabeDiensteRegistrierungTests
{
    [Fact]
    public async Task Registriert_Fabrik_Profil_und_Verwaltung_als_Singletons()
    {
        var wurzel = Path.Combine(Path.GetTempPath(), "cavea-tests", Guid.NewGuid().ToString("N"));
        var dienste = new ServiceCollection()
            .AddLogging()
            .AddSingleton(new CaveaPfade(Path.Combine(wurzel, "daten"), Path.Combine(wurzel, "lokal")))
            .AddCaveaKern()
            .AddCaveaWiedergabe();

        await using var anbieter = dienste.BuildServiceProvider(validateScopes: true);

        Assert.IsType<StreamWiedergabeFabrik>(anbieter.GetRequiredService<IStreamWiedergabeFabrik>());
        var profil = Assert.IsType<WebProfil>(anbieter.GetRequiredService<IWebProfil>());
        Assert.Equal(Path.Combine(wurzel, "lokal", "WebView2"), profil.Ordner);
        Assert.IsType<SchattenplayerVerwaltung>(anbieter.GetRequiredService<ISchattenplayerVerwaltung>());
        Assert.Same(anbieter.GetRequiredService<ISchattenplayerVerwaltung>(), anbieter.GetRequiredService<ISchattenplayerVerwaltung>());
        Assert.False(Directory.Exists(wurzel), "Registrieren und Auflösen legen noch keine Ordner an.");
    }
}
