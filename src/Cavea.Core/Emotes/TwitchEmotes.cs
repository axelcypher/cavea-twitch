namespace Cavea.Core.Emotes;

/// <summary>Bildadressen für Twitch-Emotes nach dem dokumentierten CDN-Schema.</summary>
internal static class TwitchEmotes
{
    /// <summary>
    /// Baut ein Twitch-Emote. Das Format „default“ liefert ein GIF, wenn das Emote animiert ist, sonst ein PNG;
    /// „dark“ passt zum dunklen Chat-Hintergrund.
    /// </summary>
    /// <param name="animiert">Nur bekannt, wenn das Emote aus Helix stammt (Feld <c>format</c>); aus dem IRC-Tag nicht.</param>
    public static Emote Erstellen(string id, string name, bool animiert) =>
        new(id, name, EmoteQuelle.Twitch, Bild(id, "1.0"), Bild(id, "2.0"), Bild(id, "3.0"), animiert, Nullbreite: false);

    private static Uri Bild(string id, string groesse) =>
        new($"https://static-cdn.jtvnw.net/emoticons/v2/{Uri.EscapeDataString(id)}/default/dark/{groesse}");
}
