using System.Text.RegularExpressions;

namespace Cavea.Wiedergabe;

/// <summary>Adressen von Twitch-Kanalseiten.</summary>
internal static partial class TwitchAdressen
{
    /// <summary>Kanalseite für einen Login, z. B. <c>https://www.twitch.tv/papaplatte</c>.</summary>
    /// <exception cref="ArgumentException">Wenn der Login kein gültiger Twitch-Login ist.</exception>
    public static string Kanalseite(string login)
    {
        ArgumentNullException.ThrowIfNull(login);
        if (!GueltigerLogin().IsMatch(login))
            throw new ArgumentException($"„{login}“ ist kein gültiger Twitch-Login.", nameof(login));
        return $"https://www.twitch.tv/{login.ToLowerInvariant()}";
    }

    [GeneratedRegex("^[A-Za-z0-9_]{1,25}$")]
    private static partial Regex GueltigerLogin();
}
