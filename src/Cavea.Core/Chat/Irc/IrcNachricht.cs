using System.Collections.Frozen;
using System.Text;

namespace Cavea.Core.Chat.Irc;

/// <summary>Eine IRC-Zeile nach RFC 1459 mit IRCv3-Tags, wie Twitch sie sendet.</summary>
/// <param name="Tags">Tag-Werte bereits entschlüsselt (<c>\s</c> → Leerzeichen usw.); Tags ohne Wert haben "".</param>
/// <param name="Praefix">Absender ohne führenden Doppelpunkt, z. B. „ronni!ronni@ronni.tmi.twitch.tv“.</param>
/// <param name="Kommando">Etwa „PRIVMSG“ oder „001“.</param>
/// <param name="Parameter">Alle Parameter; ein abschließender „:“-Parameter darf Leerzeichen enthalten.</param>
internal sealed record IrcNachricht(
    IReadOnlyDictionary<string, string> Tags,
    string? Praefix,
    string Kommando,
    IReadOnlyList<string> Parameter)
{
    private static readonly IReadOnlyDictionary<string, string> KeineTags = FrozenDictionary<string, string>.Empty;

    /// <summary>Wert eines Tags oder null, wenn es fehlt.</summary>
    public string? Tag(string name) => Tags.TryGetValue(name, out var wert) ? wert : null;

    /// <summary>Wert eines Tags oder null, wenn es fehlt oder leer ist.</summary>
    public string? TagMitWert(string name) => Tags.TryGetValue(name, out var wert) && wert.Length > 0 ? wert : null;

    /// <summary>Nick aus dem Präfix „nick!user@host“.</summary>
    public string? Absender
    {
        get
        {
            if (Praefix is null)
                return null;
            var ausruf = Praefix.IndexOf('!', StringComparison.Ordinal);
            return ausruf < 0 ? Praefix : Praefix[..ausruf];
        }
    }

    /// <summary>Kanal-Login ohne „#“, wenn der erste Parameter ein Kanal ist.</summary>
    public string? Kanal => Parameter.Count > 0 && Parameter[0].StartsWith('#') ? Parameter[0][1..] : null;

    /// <summary>Zweiter Parameter: Text bei PRIVMSG, USERNOTICE, NOTICE und CLEARMSG, Login bei CLEARCHAT.</summary>
    public string? Text => Parameter.Count > 1 ? Parameter[1] : null;

    /// <summary>Zerlegt eine Zeile (ohne oder mit abschließendem CRLF).</summary>
    /// <returns>Die Nachricht oder null, wenn die Zeile leer oder kein gültiges IRC ist.</returns>
    public static IrcNachricht? Parsen(string zeile)
    {
        ArgumentNullException.ThrowIfNull(zeile);
        var rest = zeile.AsSpan().TrimEnd("\r\n");

        var tags = KeineTags;
        if (rest.StartsWith('@'))
        {
            var ende = rest.IndexOf(' ');
            if (ende < 0)
                return null;
            tags = TagsParsen(rest[1..ende]);
            rest = rest[(ende + 1)..].TrimStart(' ');
        }

        string? praefix = null;
        if (rest.StartsWith(':'))
        {
            var ende = rest.IndexOf(' ');
            if (ende < 0)
                return null;
            praefix = rest[1..ende].ToString();
            rest = rest[(ende + 1)..].TrimStart(' ');
        }

        var kommandoEnde = rest.IndexOf(' ');
        var kommando = kommandoEnde < 0 ? rest : rest[..kommandoEnde];
        if (kommando.IsEmpty)
            return null;
        rest = kommandoEnde < 0 ? [] : rest[(kommandoEnde + 1)..];

        var parameter = new List<string>();
        while (true)
        {
            rest = rest.TrimStart(' ');
            if (rest.IsEmpty)
                break;
            if (rest[0] == ':')
            {
                parameter.Add(rest[1..].ToString());
                break;
            }

            var ende = rest.IndexOf(' ');
            if (ende < 0)
            {
                parameter.Add(rest.ToString());
                break;
            }

            parameter.Add(rest[..ende].ToString());
            rest = rest[(ende + 1)..];
        }

        return new IrcNachricht(tags, praefix, kommando.ToString(), parameter);
    }

    /// <summary>Entschlüsselt einen Tag-Wert nach IRCv3: <c>\:</c> → „;“, <c>\s</c> → Leerzeichen, <c>\\</c>, <c>\r</c>, <c>\n</c>.</summary>
    /// <remarks>Ein Backslash vor einem anderen Zeichen fällt weg, ein einzelner Backslash am Ende ebenso.</remarks>
    public static string TagWertEntschluesseln(ReadOnlySpan<char> wert)
    {
        if (wert.IndexOf('\\') < 0)
            return wert.ToString();

        var ergebnis = new StringBuilder(wert.Length);
        for (var i = 0; i < wert.Length; i++)
        {
            if (wert[i] != '\\')
            {
                ergebnis.Append(wert[i]);
                continue;
            }

            if (++i >= wert.Length)
                break;
            ergebnis.Append(wert[i] switch
            {
                ':' => ';',
                's' => ' ',
                'r' => '\r',
                'n' => '\n',
                var anderes => anderes,
            });
        }

        return ergebnis.ToString();
    }

    /// <summary>Verschlüsselt einen Tag-Wert für ausgehende Nachrichten (Gegenstück zu <see cref="TagWertEntschluesseln"/>).</summary>
    public static string TagWertVerschluesseln(string wert)
    {
        ArgumentNullException.ThrowIfNull(wert);
        var ergebnis = new StringBuilder(wert.Length);
        foreach (var zeichen in wert)
        {
            ergebnis.Append(zeichen switch
            {
                ';' => @"\:",
                ' ' => @"\s",
                '\\' => @"\\",
                '\r' => @"\r",
                '\n' => @"\n",
                _ => null,
            } ?? zeichen.ToString());
        }

        return ergebnis.ToString();
    }

    private static Dictionary<string, string> TagsParsen(ReadOnlySpan<char> text)
    {
        var tags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var bereich in text.Split(';'))
        {
            var tag = text[bereich];
            if (tag.IsEmpty)
                continue;
            var gleich = tag.IndexOf('=');
            var name = gleich < 0 ? tag : tag[..gleich];
            if (name.IsEmpty)
                continue;
            // Bei doppelten Schlüsseln gilt laut IRCv3 der letzte.
            tags[name.ToString()] = gleich < 0 ? "" : TagWertEntschluesseln(tag[(gleich + 1)..]);
        }

        return tags;
    }
}
