using System.Net.Http.Headers;
using Cavea.Core.Chat;
using Cavea.Core.Emotes;
using Cavea.Core.Kanaele;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cavea.Core.Twitch;

/// <summary>DI-Registrierung der Twitch-Anbindung (Anmeldung, Helix, Profilbilder, Chat, Flüstern, Emotes, Live-Status).</summary>
public static class TwitchDiensteRegistrierung
{
    private static readonly string Version = typeof(TwitchDiensteRegistrierung).Assembly.GetName().Version?.ToString(3) ?? "0";

    /// <summary>
    /// Registriert Anmeldung, Helix, Profilbilder, Chat, Flüstern, Emote-Anbieter, Live-Status und Kanalauflösung.
    /// Erwartet <see cref="IZugangsSpeicher"/>, <see cref="Einstellungen.IEinstellungen"/>,
    /// <see cref="Kanaele.IKanalliste"/> und <see cref="TimeProvider"/> aus anderen Registrierungen.
    /// </summary>
    public static IServiceCollection AddCaveaTwitch(this IServiceCollection dienste)
    {
        ArgumentNullException.ThrowIfNull(dienste);

        // Ein zweiter Aufruf soll nichts doppelt einrichten, etwa die Kennung im User-Agent der HttpClients.
        if (dienste.Any(d => d.ServiceType == typeof(Registriert)))
            return dienste;
        dienste.AddSingleton(new Registriert());

        dienste.AddHttpClient(TwitchEndpunkte.OAuthClient, client => Einrichten(client, TimeSpan.FromSeconds(15)));
        dienste.AddHttpClient(TwitchEndpunkte.HelixClient, client => Einrichten(client, TimeSpan.FromSeconds(20)));
        dienste.AddHttpClient(TwitchEndpunkte.EmoteClient, client => Einrichten(client, TimeSpan.FromSeconds(15)));

        dienste.TryAddSingleton<IWebSocketFabrik, ClientWebSocketFabrik>();
        dienste.TryAddSingleton<ITwitchAnmeldung, TwitchAnmeldung>();
        dienste.TryAddSingleton<IHelixClient, HelixClient>();
        dienste.TryAddSingleton<IProfilbilder, Profilbilder>();
        dienste.TryAddEnumerable(ServiceDescriptor.Singleton<IEmoteAnbieter, SiebenTvAnbieter>());
        dienste.TryAddEnumerable(ServiceDescriptor.Singleton<IEmoteAnbieter, BttvAnbieter>());
        dienste.TryAddEnumerable(ServiceDescriptor.Singleton<IEmoteAnbieter, FfzAnbieter>());
        dienste.TryAddSingleton<IChatDienst, ChatDienst>();
        dienste.TryAddSingleton<IFluesterDienst, FluesterDienst>();
        dienste.TryAddSingleton<ILiveStatusDienst, LiveStatusDienst>();
        dienste.TryAddSingleton<IKanalAufloeser, KanalAufloeser>();
        return dienste;
    }

    /// <summary>Markiert, dass <see cref="AddCaveaTwitch"/> schon gelaufen ist.</summary>
    private sealed class Registriert;

    private static void Einrichten(HttpClient client, TimeSpan zeitlimit)
    {
        client.Timeout = zeitlimit;
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Cavea", Version));
    }
}
