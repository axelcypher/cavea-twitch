using System.Text.RegularExpressions;
using Cavea.Core.Twitch;

namespace Cavea.Wiedergabe.Streamlink;

/// <summary>
/// Kommandozeilen für Streamlink 8.x. Alle Optionen sind gegen <c>streamlink --help</c> von Version 8.6.2 geprüft.
/// </summary>
/// <remarks>
/// Eine Streamlink-Konfigurationsdatei des Nutzers bleibt bewusst aktiv (etwa <c>twitch-api-header</c> mit
/// OAuth-Token für werbefreie Streams). Was die App zum Auswerten braucht, setzen die Argumente ausdrücklich;
/// Kommandozeilenargumente schlagen die Konfiguration.
/// Twitch-Werbung überspringt das Twitch-Plugin von sich aus (Logzeile „Will skip ad segments“); eine Option dafür
/// (früher <c>--twitch-disable-ads</c>) kennt Version 8.6.2 nicht mehr.
/// </remarks>
internal static partial class StreamlinkArgumente
{
    /// <summary>Schnittstelle des lokalen HTTP-Servers; nur dieser Rechner kommt heran.</summary>
    public const string Schnittstelle = "127.0.0.1";

    /// <summary>Feste Logzeilen-Form, auf die <see cref="StreamlinkAusgabe"/> sich verlässt.</summary>
    public const string Logformat = "[{name}][{levelname}] {message}";

    /// <summary>
    /// Streamlink als lokaler HTTP-Server (<c>--player-external-http</c>) auf <see cref="Schnittstelle"/> mit einem
    /// freien, vom System vergebenen Port. Endet der Stream, beendet sich Streamlink (nicht fortlaufend).
    /// </summary>
    public static IReadOnlyList<string> FuerWiedergabe(string login, string qualitaet, bool niedrigeLatenz)
    {
        var argumente = new List<string>
        {
            "--player-external-http",
            "--player-external-http-interface", Schnittstelle,
            "--player-external-http-port", "0",
            "--player-external-http-continuous", "no",
            "--loglevel", "info",
            "--logformat", Logformat,

            // Twitchs eigener Low-Latency-Modus setzt die Live-Kante ohnehin auf 2 Segmente; ohne ihn gilt der
            // Standard 3. Ausdrücklich gesetzt, damit eine Nutzerkonfiguration die Latenz nicht verschiebt.
            "--hls-live-edge", niedrigeLatenz ? "2" : "3",
        };
        if (niedrigeLatenz)
            argumente.Add("--twitch-low-latency");

        argumente.Add(Kanalseite(login));
        argumente.Add(QualitaetPruefen(qualitaet));
        return argumente;
    }

    /// <summary>Nur die verfügbaren Streams als JSON abfragen, ohne etwas abzuspielen.</summary>
    /// <exception cref="ArgumentException">Wenn der Login kein gültiger Twitch-Login ist.</exception>
    public static IReadOnlyList<string> FuerQualitaeten(string login) => ["--json", Kanalseite(login)];

    /// <summary>
    /// Streamlink-Qualitätsangabe wie „best“, „720p60“ oder „720p60,480p30,best“. Jeder Name beginnt mit Buchstabe,
    /// Ziffer oder Unterstrich: Ein führendes „-“ läse Streamlink als Option.
    /// </summary>
    /// <exception cref="ArgumentException">Bei leeren oder unzulässigen Zeichen.</exception>
    public static string QualitaetPruefen(string qualitaet)
    {
        ArgumentNullException.ThrowIfNull(qualitaet);
        var getrimmt = qualitaet.Trim();
        if (!GueltigeQualitaet().IsMatch(getrimmt))
            throw new ArgumentException($"„{qualitaet}“ ist keine gültige Streamlink-Qualität.", nameof(qualitaet));
        return getrimmt;
    }

    /// <exception cref="ArgumentException">Wenn der Login kein gültiger Twitch-Login ist.</exception>
    private static string Kanalseite(string login) => TwitchSeiten.Kanalseite(login).AbsoluteUri;

    [GeneratedRegex("^[A-Za-z0-9_][A-Za-z0-9_+-]*(,[A-Za-z0-9_][A-Za-z0-9_+-]*)*$", RegexOptions.CultureInvariant)]
    private static partial Regex GueltigeQualitaet();
}
