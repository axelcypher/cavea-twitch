namespace Cavea.Core.Kanaele;

/// <summary>Ein Twitch-Account, der streamt; Bezugspunkt für Stream, Chat, Watchtime und Kanalpunkte.</summary>
/// <param name="Id">Twitch-Nutzer-ID; stabil, auch wenn sich der Login ändert.</param>
/// <param name="Login">Kleingeschriebener Login, wie er in URLs und im IRC steht.</param>
/// <param name="Anzeigename">Anzeigename mit Groß-/Kleinschreibung (kann Nicht-ASCII-Zeichen enthalten).</param>
public sealed record Kanal(string Id, string Login, string Anzeigename);

/// <summary>Ob und was ein Kanal gerade streamt.</summary>
public sealed record LiveStatus(
    string KanalId,
    bool IstLive,
    string? Titel,
    string? Kategorie,
    int Zuschauer,
    DateTimeOffset? LiveSeit)
{
    public static LiveStatus Offline(string kanalId) => new(kanalId, false, null, null, 0, null);
}
