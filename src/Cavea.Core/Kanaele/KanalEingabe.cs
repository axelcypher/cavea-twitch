using Cavea.Core.Twitch;

namespace Cavea.Core.Kanaele;

/// <summary>Liest den Login aus Eingaben wie „papaplatte“, „@papaplatte“ oder „https://www.twitch.tv/papaplatte/videos“.</summary>
/// <remarks>
/// Fragt Twitch nicht: Ob es den Kanal gibt, klärt erst <see cref="IKanalAufloeser"/>. Gemeinsam genutzt vom Dialog
/// „Kanal öffnen“ und vom Startparameter <c>--kanal</c>.
/// </remarks>
public static class KanalEingabe
{
    /// <summary>Pfade, hinter denen bei Twitch der Kanal erst im zweiten Abschnitt steht.</summary>
    private static readonly string[] Vorsaetze = ["popout", "moderator", "embed"];

    /// <returns>Der kleingeschriebene Login oder null, wenn die Eingabe keiner sein kann.</returns>
    public static string? LoginAus(string? eingabe)
    {
        if (string.IsNullOrWhiteSpace(eingabe))
            return null;

        var text = eingabe.Trim();
        if (text.Contains("twitch.tv", StringComparison.OrdinalIgnoreCase))
            text = LoginAusAdresse(text);
        else if (text.StartsWith('@'))
            text = text[1..];

        return TwitchLogin.IstGueltig(text) ? text.ToLowerInvariant() : null;
    }

    private static string? LoginAusAdresse(string text)
    {
        var mitSchema = text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text;
        if (!Uri.TryCreate(mitSchema, UriKind.Absolute, out var adresse)
            || (adresse.Scheme != Uri.UriSchemeHttps && adresse.Scheme != Uri.UriSchemeHttp)
            || !TwitchSeiten.IstTwitchHost(adresse.Host))
        {
            return null;
        }

        var abschnitte = adresse.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (abschnitte.Length == 0)
            return null;
        if (abschnitte.Length > 1 && Vorsaetze.Contains(abschnitte[0], StringComparer.OrdinalIgnoreCase))
            return abschnitte[1];
        return abschnitte[0];
    }
}
