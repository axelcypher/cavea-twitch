namespace Cavea.Core.Twitch;

/// <summary>Adressen der Twitch-Webseiten, die die App öffnet (Schattenplayer, Web-Anmeldung, Kanalpunkte-Popout).</summary>
public static class TwitchSeiten
{
    public static Uri Start { get; } = new("https://www.twitch.tv/");

    public static Uri Anmeldung { get; } = new("https://www.twitch.tv/login");

    /// <summary>Kanalseite, z. B. <c>https://www.twitch.tv/papaplatte</c>.</summary>
    /// <exception cref="ArgumentException">Wenn der Login kein gültiger Twitch-Login ist.</exception>
    public static Uri Kanalseite(string login) => new(Start, TwitchLogin.Normalisieren(login));

    /// <summary>Offizielles Chat-Popout eines Kanals, über das Kanalpunkte eingelöst werden (ADR 0002).</summary>
    /// <exception cref="ArgumentException">Wenn der Login kein gültiger Twitch-Login ist.</exception>
    public static Uri ChatPopout(string login) => new(Start, $"popout/{TwitchLogin.Normalisieren(login)}/chat?popout=");

    /// <summary>Ob die Adresse eine HTTPS-Seite von twitch.tv oder einer Unterdomain (etwa id.twitch.tv) ist.</summary>
    public static bool IstTwitch(Uri? adresse) =>
        adresse is { IsAbsoluteUri: true } && adresse.Scheme == Uri.UriSchemeHttps && IstTwitchHost(adresse.Host);

    /// <summary>Ob der Hostname twitch.tv oder eine Unterdomain davon ist.</summary>
    public static bool IstTwitchHost(string? host) =>
        host is not null
        && (host.Equals("twitch.tv", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".twitch.tv", StringComparison.OrdinalIgnoreCase));
}
