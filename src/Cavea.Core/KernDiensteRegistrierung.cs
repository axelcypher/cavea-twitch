using Cavea.Core.Ablage;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Core.Tracking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cavea.Core;

public static class KernDiensteRegistrierung
{
    /// <summary>
    /// Registriert Ablagepfade, Einstellungen, Kanalliste, Tracking-Planer und App-Liste der Zugangsdaten als
    /// Singletons, außerdem <see cref="TimeProvider.System"/> und eine <see cref="ZugangsvorgabenQuelle"/> ohne Vorgaben
    /// (die App liest die echten aus der Windows-Anmeldeinformationsverwaltung). Bereits registrierte Dienste (etwa eigene <see cref="CaveaPfade"/>) bleiben erhalten.
    /// Erwartet Logging (<c>ILogger&lt;T&gt;</c>) aus dem Host.
    /// </summary>
    public static IServiceCollection AddCaveaKern(this IServiceCollection dienste)
    {
        ArgumentNullException.ThrowIfNull(dienste);
        dienste.TryAddSingleton(TimeProvider.System);
        dienste.TryAddSingleton(_ => new CaveaPfade());
        dienste.TryAddSingleton(_ => new ZugangsvorgabenQuelle(Zugangsvorgaben.Keine));
        dienste.TryAddSingleton<IEinstellungen, EinstellungsDienst>();
        dienste.TryAddSingleton<IKanalliste, Kanalliste>();
        dienste.TryAddSingleton<ITrackingPlaner, TrackingPlaner>();
        dienste.TryAddSingleton<AppListenDienst>();
        return dienste;
    }
}
