using System.Net;
using System.Net.Http.Headers;
using Cavea.Core.Ablage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cavea.Core.Updates;

/// <summary>DI-Registrierung der Updates.</summary>
public static class UpdateDiensteRegistrierung
{
    /// <summary>
    /// Registriert den GitHub-Zugang (HttpClient ohne automatische Umleitungen) und den <see cref="UpdateDienst"/> für die
    /// laufende Version <paramref name="aktuell"/>. Erwartet <see cref="IUpdateSystem"/>,
    /// <see cref="Anmeldedaten.IAnmeldedaten"/> und die Kern-Dienste.
    /// </summary>
    public static IServiceCollection AddCaveaUpdates(this IServiceCollection dienste, string aktuell)
    {
        ArgumentNullException.ThrowIfNull(dienste);
        ArgumentException.ThrowIfNullOrWhiteSpace(aktuell);
        if (dienste.Any(d => d.ServiceType == typeof(IUpdateDienst)))
            return dienste;

        dienste.AddHttpClient(GitHubUpdateHttp.HttpClientName, client =>
            {
                // Fristen setzt GitHubUpdateHttp selbst (Liste 60 s, Download 15 min).
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Cavea", aktuell));
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                // Die Umleitung auf den Speicher-Host verfolgt GitHubUpdateHttp selbst, ohne Token.
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.All,
            });
        dienste.TryAddSingleton<IUpdateHttp, GitHubUpdateHttp>();
        dienste.TryAddSingleton(sp => UpdateUmgebung.Standard(sp.GetRequiredService<CaveaPfade>(), aktuell));
        dienste.TryAddSingleton<UpdateDienst>();
        dienste.TryAddSingleton<IUpdateDienst>(sp => sp.GetRequiredService<UpdateDienst>());
        return dienste;
    }
}
