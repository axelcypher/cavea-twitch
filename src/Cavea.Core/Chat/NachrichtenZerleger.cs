using System.Globalization;
using System.Text;
using Cavea.Core.Emotes;

namespace Cavea.Core.Chat;

/// <summary>
/// Zerlegt Chattext in Fragmente: Twitch-Emotes laut IRC-Tag, Drittanbieter-Emotes per ganzem Wort,
/// Erwähnungen, Links und Text. Nullbreiten-Emotes legen sich über das vorige Emote.
/// </summary>
internal static class NachrichtenZerleger
{
    private static readonly char[] SatzzeichenAmEnde = ['.', ',', '!', '?', ':', ';', '"', '\''];

    /// <param name="text">Nachrichtentext, bei /me ohne die <c>\u0001ACTION</c>-Klammer.</param>
    /// <param name="emotesTag">
    /// IRC-Tag <c>emotes</c> („25:0-4,12-16/1902:6-10“). Die Positionen zählen Unicode-Codepoints, nicht UTF-16-Zeichen:
    /// Ein Emoji außerhalb der Basisebene ist ein Codepoint, aber zwei <see cref="char"/>.
    /// </param>
    /// <param name="ueberspringen">So viele Codepoints am Anfang gehören nicht zur Nachricht (Antwort-Präfix „@name “).</param>
    /// <param name="twitch">Bekannte Twitch-Emotes: liefern per Id die genaue Animiert-Angabe.</param>
    /// <param name="drittanbieter">7TV-, BTTV- und FFZ-Emotes des Kanals und global, nach Vorrang.</param>
    /// <param name="twitchNachName">
    /// Twitch-Emotes auch per Name erkennen. Nur für eigene Nachrichten: Für sie liefert Twitch keinen <c>emotes</c>-Tag.
    /// </param>
    public static IReadOnlyList<Fragment> Zerlegen(
        string text,
        string? emotesTag,
        int ueberspringen,
        EmoteTabelle twitch,
        EmoteTabelle drittanbieter,
        bool twitchNachName)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(ueberspringen);

        var grenzen = CodepointGrenzen(text);
        var codepoints = grenzen.Length - 1;
        var bauer = new FragmentBauer();
        var position = grenzen[Math.Min(ueberspringen, codepoints)];

        foreach (var (anfang, ende, id) in TwitchEmoteBereiche(emotesTag, grenzen, ueberspringen))
        {
            if (anfang < position)
                continue;

            WoerterZerlegen(text[position..anfang], bauer, twitch, drittanbieter, twitchNachName);
            var name = text[anfang..ende];
            bauer.Emote(twitch.NachId(id) ?? TwitchEmotes.Erstellen(id, name, animiert: false));
            position = ende;
        }

        WoerterZerlegen(text[position..], bauer, twitch, drittanbieter, twitchNachName);
        return bauer.Fertigstellen();
    }

    /// <summary>Zählt Unicode-Codepoints, wie Twitch es für Emote-Positionen und die Längengrenze tut.</summary>
    public static int Codepoints(string text) => CodepointGrenzen(text).Length - 1;

    /// <returns>UTF-16-Anfang jedes Codepoints, zuletzt die Textlänge.</returns>
    private static int[] CodepointGrenzen(string text)
    {
        var grenzen = new List<int>(text.Length + 1);
        var index = 0;
        while (index < text.Length)
        {
            grenzen.Add(index);
            // Ein einzelnes Surrogat zählt als ein Codepoint, wie bei Twitch.
            Rune.DecodeFromUtf16(text.AsSpan(index), out _, out var verbraucht);
            index += Math.Max(verbraucht, 1);
        }

        grenzen.Add(text.Length);
        return [.. grenzen];
    }

    /// <returns>Gültige Bereiche als UTF-16-Indizes (Ende exklusiv), aufsteigend sortiert.</returns>
    private static List<(int Anfang, int Ende, string Id)> TwitchEmoteBereiche(string? emotesTag, int[] grenzen, int ueberspringen)
    {
        var bereiche = new List<(int Anfang, int Ende, string Id)>();
        if (string.IsNullOrEmpty(emotesTag))
            return bereiche;

        var codepoints = grenzen.Length - 1;
        foreach (var eintrag in emotesTag.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var doppelpunkt = eintrag.IndexOf(':', StringComparison.Ordinal);
            if (doppelpunkt <= 0)
                continue;

            var id = eintrag[..doppelpunkt];
            foreach (var bereich in eintrag[(doppelpunkt + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var strich = bereich.IndexOf('-', StringComparison.Ordinal);
                if (strich <= 0
                    || !int.TryParse(bereich.AsSpan(0, strich), NumberStyles.None, CultureInfo.InvariantCulture, out var von)
                    || !int.TryParse(bereich.AsSpan(strich + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var bis)
                    || von < ueberspringen || bis < von || bis >= codepoints)
                {
                    continue;
                }

                bereiche.Add((grenzen[von], grenzen[bis + 1], id));
            }
        }

        bereiche.Sort((a, b) => a.Anfang.CompareTo(b.Anfang));
        return bereiche;
    }

    private static void WoerterZerlegen(string abschnitt, FragmentBauer bauer, EmoteTabelle twitch, EmoteTabelle drittanbieter, bool twitchNachName)
    {
        var index = 0;
        while (index < abschnitt.Length)
        {
            var ende = index;
            if (abschnitt[index] == ' ')
            {
                while (ende < abschnitt.Length && abschnitt[ende] == ' ')
                    ende++;
                bauer.Leerraum(abschnitt[index..ende]);
            }
            else
            {
                while (ende < abschnitt.Length && abschnitt[ende] != ' ')
                    ende++;
                WortZerlegen(abschnitt[index..ende], bauer, twitch, drittanbieter, twitchNachName);
            }

            index = ende;
        }
    }

    private static void WortZerlegen(string wort, FragmentBauer bauer, EmoteTabelle twitch, EmoteTabelle drittanbieter, bool twitchNachName)
    {
        var emote = (twitchNachName ? twitch.NachName(wort) : null) ?? drittanbieter.NachName(wort);
        if (emote is not null)
        {
            if (emote.Modifikator)
                bauer.Modifikator();
            else
                bauer.Emote(emote);
            return;
        }

        if (Erwaehnung(wort) is { } erwaehnung)
        {
            bauer.Fragment(new ErwaehnungFragment(wort[..erwaehnung], wort[1..erwaehnung].ToLowerInvariant()));
            bauer.Text(wort[erwaehnung..]);
            return;
        }

        if (Link(wort) is { } link)
        {
            bauer.Text(link.Vorher);
            bauer.Fragment(new LinkFragment(link.LinkText, link.Ziel));
            bauer.Text(link.Nachher);
            return;
        }

        bauer.Text(wort);
    }

    /// <returns>Länge von „@login“ am Wortanfang oder null, wenn das Wort keine Erwähnung ist.</returns>
    private static int? Erwaehnung(string wort)
    {
        if (wort.Length < 2 || wort[0] != '@')
            return null;

        var ende = 1;
        while (ende < wort.Length && (char.IsAsciiLetterOrDigit(wort[ende]) || wort[ende] == '_'))
            ende++;
        var laenge = ende - 1;
        return laenge is >= 1 and <= 25 ? ende : null;
    }

    /// <summary>Erkennt http(s)-Adressen und „www.“-Adressen; Satzzeichen und Klammern drumherum bleiben Text.</summary>
    private static (string Vorher, string LinkText, Uri Ziel, string Nachher)? Link(string wort)
    {
        var anfang = 0;
        while (anfang < wort.Length && wort[anfang] is '(' or '"' or '\'' or '<')
            anfang++;

        var ende = wort.Length;
        while (ende > anfang)
        {
            var letztes = wort[ende - 1];
            var schliessendeKlammer = letztes == ')' && !wort.AsSpan(anfang, ende - anfang).Contains('(');
            if (!SatzzeichenAmEnde.Contains(letztes) && !schliessendeKlammer && letztes != '>')
                break;
            ende--;
        }

        var kern = wort[anfang..ende];
        string adresse;
        if (kern.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || kern.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            adresse = kern;
        else if (kern.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && kern.Length > 4)
            adresse = "https://" + kern;
        else
            return null;

        if (!Uri.TryCreate(adresse, UriKind.Absolute, out var ziel)
            || (ziel.Scheme != Uri.UriSchemeHttp && ziel.Scheme != Uri.UriSchemeHttps)
            || !ziel.Host.Contains('.', StringComparison.Ordinal))
        {
            return null;
        }

        return (wort[..anfang], kern, ziel, wort[ende..]);
    }

    /// <summary>Sammelt Fragmente, fasst Text zusammen und hängt Nullbreiten-Emotes an das vorige Emote.</summary>
    private sealed class FragmentBauer
    {
        private readonly List<object> _teile = [];
        private bool _naechstenLeerraumVerwerfen;

        public void Text(string text)
        {
            if (text.Length == 0)
                return;
            _naechstenLeerraumVerwerfen = false;
            TextAnhaengen(text);
        }

        public void Leerraum(string leerraum)
        {
            if (_naechstenLeerraumVerwerfen)
            {
                _naechstenLeerraumVerwerfen = false;
                return;
            }

            TextAnhaengen(leerraum);
        }

        public void Emote(Emote emote)
        {
            _naechstenLeerraumVerwerfen = false;
            if (emote.Nullbreite && VorigesEmote() is { } vorig)
            {
                // Der Leerraum zwischen Emote und Überlagerung entfällt, beide liegen übereinander.
                if (_teile[^1] is StringBuilder)
                    _teile.RemoveAt(_teile.Count - 1);
                vorig.Ueberlagerungen.Add(emote);
                return;
            }

            _teile.Add(new EmoteTeil(emote, []));
        }

        /// <summary>Ein Effekt-Modifier wird nicht gezeigt, samt dem Leerraum, der ihn vom Nachbarn trennt.</summary>
        public void Modifikator()
        {
            if (_teile.Count > 0 && _teile[^1] is StringBuilder text && IstLeerraum(text))
                _teile.RemoveAt(_teile.Count - 1);
            else
                _naechstenLeerraumVerwerfen = true;
        }

        public void Fragment(Fragment fragment)
        {
            _naechstenLeerraumVerwerfen = false;
            _teile.Add(fragment);
        }

        public IReadOnlyList<Fragment> Fertigstellen() =>
            _teile.Select(teil => teil switch
            {
                StringBuilder text => new TextFragment(text.ToString()),
                EmoteTeil emote => new EmoteFragment(emote.Emote, [.. emote.Ueberlagerungen]),
                _ => (Fragment)teil,
            }).ToList();

        private void TextAnhaengen(string text)
        {
            if (_teile.Count > 0 && _teile[^1] is StringBuilder bisher)
                bisher.Append(text);
            else
                _teile.Add(new StringBuilder(text));
        }

        /// <summary>Das vorige Emote, wenn höchstens Leerraum dazwischen liegt.</summary>
        private EmoteTeil? VorigesEmote()
        {
            if (_teile.Count == 0)
                return null;
            if (_teile[^1] is EmoteTeil direkt)
                return direkt;
            if (_teile.Count >= 2 && _teile[^1] is StringBuilder text && IstLeerraum(text) && _teile[^2] is EmoteTeil davor)
                return davor;
            return null;
        }

        private static bool IstLeerraum(StringBuilder text)
        {
            foreach (var abschnitt in text.GetChunks())
            {
                if (!abschnitt.Span.IsWhiteSpace())
                    return false;
            }

            return true;
        }

        private sealed record EmoteTeil(Emote Emote, List<Emote> Ueberlagerungen);
    }
}
