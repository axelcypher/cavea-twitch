using Cavea.Core.Anmeldedaten;
using E = Cavea.Core.Einstellungen.Einstellungen;

namespace Cavea.Core.Tests.Anmeldedaten;

/// <summary>Testhilfen für die Verweise der Zugangsfelder.</summary>
internal static class Verweishilfen
{
    /// <summary>
    /// Die Einstellungen mit <paramref name="text"/> als Verweis von <paramref name="zugang"/> (null heißt Standard);
    /// Gegenstück zu <see cref="Zugangstabelle.VerweisText"/>. Ein neuer Zugang ohne Zweig hier lässt die Tests scheitern.
    /// </summary>
    public static E MitVerweis(E einstellungen, Zugang zugang, string? text) => zugang switch
    {
        Zugang.TwitchClientId => einstellungen with { TwitchClientIdVerweis = text },
        Zugang.YamtrackAdresse => einstellungen with { YamtrackAdresseVerweis = text },
        Zugang.YamtrackToken => einstellungen with { YamtrackTokenVerweis = text },
        _ => throw new ArgumentOutOfRangeException(nameof(zugang), zugang, "Unbekannter Zugang."),
    };
}
