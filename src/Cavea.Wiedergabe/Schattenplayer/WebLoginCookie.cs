using Cavea.Core.Twitch;
using Microsoft.Web.WebView2.Core;

namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>Erkennt einen twitch.tv-Login am Cookie „auth-token“; einzige Stelle dafür (Web-Profil und Web-Anmeldung).</summary>
public static class WebLoginCookie
{
    /// <summary>Name des Login-Cookies von twitch.tv.</summary>
    public const string Name = "auth-token";

    /// <summary>Ob unter den Cookies ein nicht leeres Login-Cookie ist.</summary>
    public static bool IstAngemeldet(IEnumerable<KeyValuePair<string, string>> cookies)
    {
        ArgumentNullException.ThrowIfNull(cookies);
        return cookies.Any(c => c.Key == Name && !string.IsNullOrEmpty(c.Value));
    }

    /// <summary>Fragt die Cookies für twitch.tv bei einem laufenden WebView2 ab.</summary>
    public static async Task<bool> PruefenAsync(CoreWebView2CookieManager cookies)
    {
        ArgumentNullException.ThrowIfNull(cookies);
        var liste = await cookies.GetCookiesAsync(TwitchSeiten.Start.AbsoluteUri).ConfigureAwait(true);
        return IstAngemeldet(liste.Select(c => KeyValuePair.Create(c.Name, c.Value)));
    }
}
