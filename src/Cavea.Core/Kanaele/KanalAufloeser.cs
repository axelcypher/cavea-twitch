using System.Text.RegularExpressions;
using Cavea.Core.Twitch;

namespace Cavea.Core.Kanaele;

/// <summary>Löst Eingaben wie „papaplatte“, „@papaplatte“ oder „https://www.twitch.tv/papaplatte/videos“ über Helix auf.</summary>
internal sealed partial class KanalAufloeser(IHelixClient helix) : IKanalAufloeser
{
    /// <summary>Pfade, hinter denen bei Twitch der Kanal erst im zweiten Abschnitt steht.</summary>
    private static readonly string[] Vorsaetze = ["popout", "moderator", "embed"];

    /// <remarks>Ungültige Eingaben ergeben null, ohne Twitch zu fragen.</remarks>
    public async Task<Kanal?> AufloesenAsync(string eingabe, CancellationToken ct)
    {
        if (LoginAusEingabe(eingabe) is not { } login)
            return null;

        var nutzer = await helix.NutzerNachLoginAsync([login], ct);
        return nutzer.FirstOrDefault(n => string.Equals(n.Login, login, StringComparison.OrdinalIgnoreCase))?.AlsKanal();
    }

    public Task<IReadOnlyList<Kanal>> GefolgteKanaeleAsync(CancellationToken ct) => helix.GefolgteKanaeleAsync(ct);

    /// <returns>Der kleingeschriebene Login oder null, wenn die Eingabe keiner sein kann.</returns>
    internal static string? LoginAusEingabe(string? eingabe)
    {
        if (string.IsNullOrWhiteSpace(eingabe))
            return null;

        var text = eingabe.Trim();
        if (text.Contains("twitch.tv", StringComparison.OrdinalIgnoreCase))
            text = LoginAusAdresse(text);
        else if (text.StartsWith('@'))
            text = text[1..];

        return text is not null && Login().IsMatch(text) ? text.ToLowerInvariant() : null;
    }

    private static string? LoginAusAdresse(string text)
    {
        var mitSchema = text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text;
        if (!Uri.TryCreate(mitSchema, UriKind.Absolute, out var adresse)
            || (adresse.Scheme != Uri.UriSchemeHttps && adresse.Scheme != Uri.UriSchemeHttp)
            || !(adresse.Host.Equals("twitch.tv", StringComparison.OrdinalIgnoreCase)
                 || adresse.Host.EndsWith(".twitch.tv", StringComparison.OrdinalIgnoreCase)))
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

    [GeneratedRegex("^[a-zA-Z0-9_]{1,25}$", RegexOptions.CultureInvariant)]
    private static partial Regex Login();
}
