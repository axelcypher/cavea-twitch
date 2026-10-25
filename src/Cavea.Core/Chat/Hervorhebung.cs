using System.Text.RegularExpressions;

namespace Cavea.Core.Chat;

/// <summary>Prüft, ob ein Text eines der Hervorhebungswörter als ganzes Wort enthält (ohne Groß-/Kleinschreibung).</summary>
internal sealed class Hervorhebung
{
    private static readonly TimeSpan Zeitlimit = TimeSpan.FromMilliseconds(100);

    private readonly Regex? _muster;

    private Hervorhebung(Regex? muster) => _muster = muster;

    public static Hervorhebung Keine { get; } = new(null);

    /// <param name="woerter">Etwa eigener Login, Anzeigename und die Hervorhebungen aus den Einstellungen.</param>
    public static Hervorhebung Erstellen(IEnumerable<string?> woerter)
    {
        ArgumentNullException.ThrowIfNull(woerter);
        var liste = woerter
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Select(w => w!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(w => w.Length)
            .ToList();
        if (liste.Count == 0)
            return Keine;

        // Wortgrenze heißt hier: kein Buchstabe, keine Ziffer und kein Unterstrich direkt davor oder danach.
        // So trifft „tobi“ in „@tobi,“ und „tobi!“, aber nicht in „tobias“.
        var muster = $@"(?<![\p{{L}}\p{{N}}_])(?:{string.Join('|', liste.Select(Regex.Escape))})(?![\p{{L}}\p{{N}}_])";
        return new Hervorhebung(new Regex(muster, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Zeitlimit));
    }

    public bool Trifft(string text)
    {
        if (_muster is null || string.IsNullOrEmpty(text))
            return false;
        try
        {
            return _muster.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
