using Microsoft.Extensions.Logging;

namespace Cavea.Core.Anmeldedaten;

/// <summary>Liest generische Einträge der Windows-Anmeldeinformationsverwaltung.</summary>
public interface IAnmeldedaten
{
    /// <summary>
    /// Das Kennwort des generischen Eintrags <paramref name="ziel"/> ohne umgebende Leerzeichen; null, wenn es den
    /// Eintrag nicht gibt, er leer ist oder sich nicht lesen lässt.
    /// </summary>
    string? Lesen(string ziel);
}

/// <summary>
/// Zugangsdaten, die wie bei Scry in der Windows-Anmeldeinformationsverwaltung stehen statt in den Einstellungen:
/// Twitch-Client-ID, Yamtrack-Adresse und Yamtrack-Token. Was dort steht, hat Vorrang und lässt sich nur dort ändern.
/// </summary>
/// <remarks>
/// Einmal beim Start gelesen; Änderungen wirken nach einem Neustart. Bewusst kein record: Dessen ToString würde das
/// Token ausgeben.
/// </remarks>
public sealed class Zugangsvorgaben
{
    /// <summary>Eintrag mit der Client-ID der eigenen Twitch-Anwendung.</summary>
    public const string TwitchClientIdZiel = "cavea/twitch/clientid";

    /// <summary>Eintrag mit der Adresse der eigenen Yamtrack-Instanz (yamtrack-plus).</summary>
    public const string YamtrackAdresseZiel = "cavea/yamtrack-plus/url";

    /// <summary>Eintrag mit dem API-Token für Yamtrack.</summary>
    public const string YamtrackTokenZiel = "cavea/yamtrack-plus/apitoken";

    public Zugangsvorgaben(string? twitchClientId, string? yamtrackAdresse, string? yamtrackToken)
    {
        TwitchClientId = Bereinigen(twitchClientId);
        YamtrackAdresse = Bereinigen(yamtrackAdresse);
        YamtrackToken = Bereinigen(yamtrackToken);
    }

    /// <summary>Nichts vorgegeben: Alles kommt aus den Einstellungen.</summary>
    public static Zugangsvorgaben Keine { get; } = new(null, null, null);

    public string? TwitchClientId { get; }

    public string? YamtrackAdresse { get; }

    public string? YamtrackToken { get; }

    /// <summary>Liest die drei Einträge und protokolliert, welche es gibt (nie ihre Werte).</summary>
    public static Zugangsvorgaben Laden(IAnmeldedaten anmeldedaten, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(anmeldedaten);
        ArgumentNullException.ThrowIfNull(logger);

        var vorgaben = new Zugangsvorgaben(
            anmeldedaten.Lesen(TwitchClientIdZiel), anmeldedaten.Lesen(YamtrackAdresseZiel), anmeldedaten.Lesen(YamtrackTokenZiel));
        if (vorgaben.Vorhandene().Any())
            logger.LogInformation("Aus der Windows-Anmeldeinformationsverwaltung: {Eintraege}.", vorgaben);
        return vorgaben;
    }

    /// <summary>Die Namen der vorhandenen Einträge, ohne Werte.</summary>
    public override string ToString() => Vorhandene().Any() ? string.Join(", ", Vorhandene()) : "keine";

    private IEnumerable<string> Vorhandene()
    {
        if (TwitchClientId is not null)
            yield return TwitchClientIdZiel;
        if (YamtrackAdresse is not null)
            yield return YamtrackAdresseZiel;
        if (YamtrackToken is not null)
            yield return YamtrackTokenZiel;
    }

    private static string? Bereinigen(string? wert) => string.IsNullOrWhiteSpace(wert) ? null : wert.Trim();
}
