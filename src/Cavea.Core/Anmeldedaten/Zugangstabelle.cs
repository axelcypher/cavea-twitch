using Cavea.Core.Updates;

namespace Cavea.Core.Anmeldedaten;

/// <summary>Die Zugangsdaten, die Cavea aus dem Windows-Tresor lesen kann.</summary>
public enum Zugang
{
    /// <summary>Client-ID der eigenen Twitch-Anwendung.</summary>
    TwitchClientId,

    /// <summary>Adresse der eigenen Yamtrack-Instanz (yamtrack-plus).</summary>
    YamtrackAdresse,

    /// <summary>API-Token für Yamtrack.</summary>
    YamtrackToken,
}

/// <summary>Ein Zugang mit Standardpfad in Vault, altem Tresor-Namen (Ersatz) und Zweck für die Anzeige.</summary>
/// <param name="Zugang">Welcher Zugang.</param>
/// <param name="Standard">Das Vault-Feld des Standards; der Tresor-Name folgt der Namensregel.</param>
/// <param name="AlterName">Der Tresor-Name aus der Zeit vor der Namensregel; gelesen, wenn der Standard-Eintrag fehlt.</param>
/// <param name="Zweck">Klartext für App-Liste und Einstellungen, nie ein Wert.</param>
public sealed record ZugangsEintrag(Zugang Zugang, VaultQuelle Standard, string AlterName, string Zweck);

/// <summary>
/// Die einzige Stelle mit Caveas Standardpfaden in Vault (Mount <c>apps</c>), den alten Tresor-Namen und dem
/// Update-Token. Korrekturen an den Pfaden gehören nur hierher.
/// </summary>
public static class Zugangstabelle
{
    /// <summary>Der Mount aller Standardpfade.</summary>
    public const string Mount = VaultQuelle.RegelMount;

    /// <summary>Twitch-Anwendung: <c>apps/windows/cavea/oauth#CLIENT_ID</c>, früher <c>cavea/twitch/clientid</c>.</summary>
    public static ZugangsEintrag TwitchClientId { get; } = new(
        Zugang.TwitchClientId, VaultQuelle.Erzeugen(Mount, "windows/cavea/oauth", "CLIENT_ID"), "cavea/twitch/clientid", "Twitch-Anwendung: Client-ID");

    /// <summary>Yamtrack: <c>apps/server/yamtrack/api-cavea#URL</c>, früher <c>cavea/yamtrack-plus/url</c>.</summary>
    public static ZugangsEintrag YamtrackAdresse { get; } = new(
        Zugang.YamtrackAdresse, VaultQuelle.Erzeugen(Mount, "server/yamtrack/api-cavea", "URL"), "cavea/yamtrack-plus/url", "Yamtrack: Adresse der Instanz");

    /// <summary>Yamtrack: <c>apps/server/yamtrack/api-cavea#TOKEN</c>, früher <c>cavea/yamtrack-plus/apitoken</c>.</summary>
    public static ZugangsEintrag YamtrackToken { get; } = new(
        Zugang.YamtrackToken, VaultQuelle.Erzeugen(Mount, "server/yamtrack/api-cavea", "TOKEN"), "cavea/yamtrack-plus/apitoken", "Yamtrack: API-Token");

    /// <summary>Alle Zugänge in der Reihenfolge von <see cref="Zugang"/>.</summary>
    public static IReadOnlyList<ZugangsEintrag> Alle { get; } = [TwitchClientId, YamtrackAdresse, YamtrackToken];

    /// <summary>
    /// Vault-Feld des Update-Tokens, gemeinsam für alle Latinum-Apps. Einzige Ausnahme von der Namensregel: Der
    /// Tresor-Name bleibt <see cref="UpdateQuelle.TokenZiel"/>.
    /// </summary>
    public static VaultQuelle UpdateTokenQuelle { get; } = VaultQuelle.Erzeugen(Mount, "extern/github/latinum-releases-read", "TOKEN");

    /// <summary>Zweck des Update-Tokens für App-Liste und Einstellungen.</summary>
    public const string UpdateTokenZweck = "Updates: GitHub-Token für die Releases";

    /// <summary>Der Eintrag zu <paramref name="zugang"/>.</summary>
    public static ZugangsEintrag Eintrag(Zugang zugang) => zugang switch
    {
        Zugang.TwitchClientId => TwitchClientId,
        Zugang.YamtrackAdresse => YamtrackAdresse,
        Zugang.YamtrackToken => YamtrackToken,
        _ => throw new ArgumentOutOfRangeException(nameof(zugang), zugang, "Unbekannter Zugang."),
    };

    /// <summary>Der eingetragene Verweis eines Zugangs (Text aus den Einstellungen; null heißt Standard).</summary>
    public static string? VerweisText(Einstellungen.Einstellungen einstellungen, Zugang zugang)
    {
        ArgumentNullException.ThrowIfNull(einstellungen);
        return zugang switch
        {
            Zugang.TwitchClientId => einstellungen.TwitchClientIdVerweis,
            Zugang.YamtrackAdresse => einstellungen.YamtrackAdresseVerweis,
            Zugang.YamtrackToken => einstellungen.YamtrackTokenVerweis,
            _ => throw new ArgumentOutOfRangeException(nameof(zugang), zugang, "Unbekannter Zugang."),
        };
    }

    /// <summary>Die Einstellungen mit <paramref name="text"/> als Verweis von <paramref name="zugang"/> (null heißt Standard).</summary>
    /// <remarks>Gegenstück zu <see cref="VerweisText"/>; der Text wird unverändert übernommen.</remarks>
    public static Einstellungen.Einstellungen MitVerweis(Einstellungen.Einstellungen einstellungen, Zugang zugang, string? text)
    {
        ArgumentNullException.ThrowIfNull(einstellungen);
        return zugang switch
        {
            Zugang.TwitchClientId => einstellungen with { TwitchClientIdVerweis = text },
            Zugang.YamtrackAdresse => einstellungen with { YamtrackAdresseVerweis = text },
            Zugang.YamtrackToken => einstellungen with { YamtrackTokenVerweis = text },
            _ => throw new ArgumentOutOfRangeException(nameof(zugang), zugang, "Unbekannter Zugang."),
        };
    }

    /// <summary>Der aufgelöste Verweis eines Zugangs; ein ungültiger Text gilt als Standard.</summary>
    public static Zugangsverweis Verweis(Einstellungen.Einstellungen einstellungen, Zugang zugang)
    {
        var standard = Eintrag(zugang).Standard;
        return Zugangsverweis.Lesen(VerweisText(einstellungen, zugang), standard) ?? Zugangsverweis.Standard(standard);
    }
}
