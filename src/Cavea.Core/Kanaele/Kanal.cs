namespace Cavea.Core.Kanaele;

/// <summary>Ein Twitch-Account, der streamt; Bezugspunkt für Stream, Chat, Watchtime und Kanalpunkte.</summary>
/// <param name="Id">Twitch-Nutzer-ID; stabil, auch wenn sich der Login ändert.</param>
/// <param name="Login">Kleingeschriebener Login, wie er in URLs und im IRC steht.</param>
/// <param name="Anzeigename">Anzeigename mit Groß-/Kleinschreibung (kann Nicht-ASCII-Zeichen enthalten).</param>
public sealed record Kanal(string Id, string Login, string Anzeigename);

/// <summary>Ob und was ein Kanal gerade streamt.</summary>
/// <param name="KanalId">Twitch-Nutzer-ID des Kanals.</param>
/// <param name="IstLive">Ob der Kanal gerade sendet.</param>
/// <param name="Titel">Titel des laufenden Streams.</param>
/// <param name="Kategorie">Name der Kategorie (des Spiels), etwa „Just Chatting“.</param>
/// <param name="Zuschauer">Zuschauerzahl laut Twitch.</param>
/// <param name="LiveSeit">Beginn des laufenden Streams.</param>
/// <param name="KategorieId">Twitch-ID der Kategorie (<c>game_id</c>), falls bekannt.</param>
/// <param name="StreamId">Twitch-ID des laufenden Streams; ändert sich bei jedem Neustart des Streams.</param>
public sealed record LiveStatus(
    string KanalId,
    bool IstLive,
    string? Titel,
    string? Kategorie,
    int Zuschauer,
    DateTimeOffset? LiveSeit,
    string? KategorieId = null,
    string? StreamId = null)
{
    public static LiveStatus Offline(string kanalId) => new(kanalId, false, null, null, 0, null);
}
