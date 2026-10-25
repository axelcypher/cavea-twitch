namespace Cavea.Core.Twitch;

/// <summary>
/// Feste Adressen der Twitch-APIs (OAuth, Helix, IRC, EventSub) und Namen der benannten HttpClients.
/// Webseiten, die die App öffnet, stehen in <see cref="TwitchSeiten"/>.
/// </summary>
internal static class TwitchEndpunkte
{
    public static readonly Uri OAuth = new("https://id.twitch.tv/oauth2/");

    public static readonly Uri Helix = new("https://api.twitch.tv/helix/");

    public static readonly Uri Irc = new("wss://irc-ws.chat.twitch.tv:443");

    public static readonly Uri EventSub = new("wss://eventsub.wss.twitch.tv/ws");

    /// <summary>HttpClient für id.twitch.tv (Device-Code, Token, Prüfen, Widerrufen).</summary>
    public const string OAuthClient = "Cavea.Twitch.OAuth";

    /// <summary>HttpClient für die Helix-API.</summary>
    public const string HelixClient = "Cavea.Twitch.Helix";

    /// <summary>HttpClient für die Emote-Anbieter 7TV, BTTV und FFZ.</summary>
    public const string EmoteClient = "Cavea.Emotes";
}
