using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Cavea.Core.Twitch;

/// <summary>Einzige Prüfung von Twitch-Logins in der App (IRC, Streamlink, Schattenplayer, Eingaben).</summary>
/// <remarks>
/// Twitch-Logins bestehen aus Buchstaben, Ziffern und Unterstrich, höchstens 25 Zeichen, und werden kleingeschrieben
/// verwendet. Eingaben mit Großbuchstaben gelten als gültig und werden normalisiert.
/// </remarks>
public static partial class TwitchLogin
{
    public const int MaxLaenge = 25;

    public static bool IstGueltig([NotNullWhen(true)] string? login) => login is not null && Muster().IsMatch(login);

    /// <summary>Prüft den Login und liefert ihn kleingeschrieben.</summary>
    /// <exception cref="ArgumentException">Wenn der Login kein gültiger Twitch-Login ist.</exception>
    public static string Normalisieren(string login, [CallerArgumentExpression(nameof(login))] string? parameter = null)
    {
        Pruefen(login, parameter);
        return login.ToLowerInvariant();
    }

    /// <exception cref="ArgumentException">Wenn der Login kein gültiger Twitch-Login ist.</exception>
    public static void Pruefen(string login, [CallerArgumentExpression(nameof(login))] string? parameter = null)
    {
        ArgumentNullException.ThrowIfNull(login, parameter);
        if (!IstGueltig(login))
            throw new ArgumentException($"„{login}“ ist kein gültiger Twitch-Login.", parameter);
    }

    [GeneratedRegex("^[A-Za-z0-9_]{1,25}$", RegexOptions.CultureInvariant)]
    private static partial Regex Muster();
}
