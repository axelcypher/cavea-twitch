using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cavea.Core.Yamtrack;

/// <summary>DI-Registrierung des Yamtrack-Scrobblings.</summary>
public static class YamtrackDiensteRegistrierung
{
    private static readonly string Version = typeof(YamtrackDiensteRegistrierung).Assembly.GetName().Version?.ToString(3) ?? "0";

    /// <summary>
    /// Registriert Client und Scrobbler. Erwartet <see cref="IYamtrackTokenSpeicher"/>, die Kern-Dienste
    /// (<see cref="Einstellungen.IEinstellungen"/>, <see cref="Ablage.CaveaPfade"/>, <see cref="TimeProvider"/>) und
    /// <see cref="Twitch.IProfilbilder"/> (aus <c>AddCaveaTwitch</c>) für die Profilbilder.
    /// </summary>
    public static IServiceCollection AddCaveaYamtrack(this IServiceCollection dienste)
    {
        ArgumentNullException.ThrowIfNull(dienste);
        if (dienste.Any(d => d.ServiceType == typeof(IYamtrackClient)))
            return dienste;

        dienste.AddHttpClient(YamtrackClient.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Cavea", Version));
        });
        dienste.TryAddSingleton<IYamtrackClient, YamtrackClient>();
        dienste.TryAddSingleton<IYamtrackScrobbler, YamtrackScrobbler>();
        return dienste;
    }
}
