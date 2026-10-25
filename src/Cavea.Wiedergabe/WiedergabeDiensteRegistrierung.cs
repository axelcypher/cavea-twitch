using Cavea.Wiedergabe.Schattenplayer;
using Cavea.Wiedergabe.Stream;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cavea.Wiedergabe;

public static class WiedergabeDiensteRegistrierung
{
    /// <summary>
    /// Registriert Stream-Wiedergabe (Streamlink + libmpv), WebView2-Profil und Schattenplayer-Verwaltung als Singletons.
    /// Erwartet <see cref="Core.Ablage.CaveaPfade"/> und <see cref="Core.Einstellungen.IEinstellungen"/> aus
    /// <c>AddCaveaKern</c> sowie Logging aus dem Host.
    /// </summary>
    public static IServiceCollection AddCaveaWiedergabe(this IServiceCollection dienste)
    {
        ArgumentNullException.ThrowIfNull(dienste);
        dienste.TryAddSingleton(TimeProvider.System);
        dienste.TryAddSingleton<IStreamWiedergabeFabrik, StreamWiedergabeFabrik>();
        dienste.TryAddSingleton<IWebProfil, WebProfil>();
        dienste.TryAddSingleton<ISchattenplayerVerwaltung, SchattenplayerVerwaltung>();
        return dienste;
    }
}
