namespace Cavea.Core.Twitch;

/// <summary>Laufende Geräteanmeldung: Der Nutzer gibt <see cref="NutzerCode"/> unter <see cref="PruefAdresse"/> ein.</summary>
public sealed record GeraeteAnmeldung(
    string GeraeteCode,
    string NutzerCode,
    Uri PruefAdresse,
    DateTimeOffset GueltigBis,
    TimeSpan Abfrageintervall)
{
    // Der Gerätecode ist ein Geheimnis und gehört nicht in Logs.
    public override string ToString() => $"GeraeteAnmeldung {{ NutzerCode = {NutzerCode}, GueltigBis = {GueltigBis:O} }}";
}

/// <summary>API-Zugang des angemeldeten Nutzers (zweiter, von der Web-Anmeldung der Schattenplayer getrennter Login).</summary>
public sealed record TwitchZugang(
    string ZugriffsToken,
    string? AktualisierungsToken,
    DateTimeOffset LaeuftAb,
    IReadOnlyList<string> Berechtigungen,
    string NutzerId,
    string Login,
    string Anzeigename)
{
    // Tokens gehören nicht in Logs.
    public override string ToString() =>
        $"TwitchZugang {{ Login = {Login}, NutzerId = {NutzerId}, LaeuftAb = {LaeuftAb:O}, Berechtigungen = {string.Join(' ', Berechtigungen)} }}";
}

/// <summary>Berechtigungen, die die App anfordert.</summary>
public static class TwitchBerechtigungen
{
    public static IReadOnlyList<string> Alle { get; } =
    [
        "chat:read",
        "chat:edit",
        "user:read:follows",
        "user:read:emotes",
        "user:read:whispers",
        "user:manage:whispers",
    ];
}

public enum AnmeldeZustand
{
    Abgemeldet,
    Angemeldet,

    /// <summary>Gespeicherter Zugang ist abgelaufen und ließ sich nicht erneuern; neue Anmeldung nötig.</summary>
    Abgelaufen,
}

/// <summary>Anmeldung bei der offiziellen Twitch-API per Device-Code-Flow, inklusive Token-Erneuerung.</summary>
/// <remarks><see cref="ZugangGeaendert"/> kann auf beliebigen Threads kommen.</remarks>
public interface ITwitchAnmeldung
{
    AnmeldeZustand Zustand { get; }

    TwitchZugang? Zugang { get; }

    event EventHandler? ZugangGeaendert;

    /// <summary>Lädt einen gespeicherten Zugang, prüft ihn bei Twitch und erneuert ihn bei Bedarf.</summary>
    /// <returns>true, wenn danach ein gültiger Zugang besteht.</returns>
    Task<bool> WiederherstellenAsync(CancellationToken ct);

    /// <exception cref="TwitchKonfigurationsFehler">Wenn keine Client-ID eingestellt ist.</exception>
    Task<GeraeteAnmeldung> AnmeldungBeginnenAsync(CancellationToken ct);

    /// <summary>Wartet, bis der Nutzer die Anmeldung freigibt, und speichert den Zugang.</summary>
    /// <exception cref="TwitchAnmeldeFehler">Bei Ablehnung oder abgelaufenem Code.</exception>
    Task AnmeldungAbschliessenAsync(GeraeteAnmeldung anmeldung, CancellationToken ct);

    /// <summary>Liefert ein gültiges Zugriffstoken und erneuert es vorher, falls es bald abläuft.</summary>
    /// <exception cref="TwitchAnmeldeFehler">Wenn kein Zugang besteht oder die Erneuerung scheitert.</exception>
    Task<string> GueltigesTokenAsync(CancellationToken ct);

    /// <summary>
    /// Erneuert den Zugang, nachdem Twitch <paramref name="abgelehntesToken"/> abgelehnt hat (HTTP 401, IRC-Anmeldefehler).
    /// Hat ein anderer Aufruf inzwischen schon erneuert, kommt dessen Token zurück, ohne erneut zu erneuern.
    /// </summary>
    /// <exception cref="TwitchAnmeldeFehler">Wenn kein Zugang besteht oder die Erneuerung scheitert.</exception>
    Task<string> ErneuernNachAblehnungAsync(string abgelehntesToken, CancellationToken ct) => GueltigesTokenAsync(ct);

    /// <summary>Widerruft das Token bei Twitch (best effort) und löscht den gespeicherten Zugang.</summary>
    Task AbmeldenAsync(CancellationToken ct);
}

/// <summary>Speichert den Zugang dauerhaft; die Windows-Implementierung verschlüsselt mit DPAPI.</summary>
public interface IZugangsSpeicher
{
    Task<TwitchZugang?> LadenAsync(CancellationToken ct);

    /// <param name="zugang">null löscht den gespeicherten Zugang.</param>
    Task SpeichernAsync(TwitchZugang? zugang, CancellationToken ct);
}

/// <summary>Basis aller fachlich behandelbaren Twitch-Fehler; die Meldung ist für Nutzer formuliert (deutsch).</summary>
public class TwitchFehler : Exception
{
    public TwitchFehler(string meldung) : base(meldung) { }

    public TwitchFehler(string meldung, Exception innere) : base(meldung, innere) { }
}

public sealed class TwitchAnmeldeFehler : TwitchFehler
{
    public TwitchAnmeldeFehler(string meldung) : base(meldung) { }

    public TwitchAnmeldeFehler(string meldung, Exception innere) : base(meldung, innere) { }
}

public sealed class TwitchKonfigurationsFehler : TwitchFehler
{
    public TwitchKonfigurationsFehler(string meldung) : base(meldung) { }
}

/// <summary>Fehlerantwort der Helix-API.</summary>
public sealed class HelixFehler : TwitchFehler
{
    public HelixFehler(int statusCode, string meldung) : base(meldung) => StatusCode = statusCode;

    /// <param name="statusCode">HTTP-Status; 0, wenn Twitch gar nicht erreichbar war.</param>
    public HelixFehler(int statusCode, string meldung, Exception innere) : base(meldung, innere) => StatusCode = statusCode;

    /// <summary>HTTP-Status der Antwort; 0, wenn Twitch gar nicht erreichbar war.</summary>
    public int StatusCode { get; }
}
