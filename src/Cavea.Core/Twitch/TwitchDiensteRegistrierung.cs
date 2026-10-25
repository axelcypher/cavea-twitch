using Microsoft.Extensions.DependencyInjection;

namespace Cavea.Core.Twitch;

public static class TwitchDiensteRegistrierung
{
    /// <summary>
    /// Registriert Anmeldung, Helix, Chat, Flüstern, Emote-Anbieter, Live-Status und Kanalauflösung.
    /// Erwartet <see cref="IZugangsSpeicher"/>, <see cref="Einstellungen.IEinstellungen"/>,
    /// <see cref="Kanaele.IKanalliste"/> und <see cref="TimeProvider"/> aus anderen Registrierungen.
    /// </summary>
    // Platzhalter des Gerüsts; die Implementierung folgt mit den Twitch-Diensten.
    public static IServiceCollection AddCaveaTwitch(this IServiceCollection dienste) => dienste;
}
