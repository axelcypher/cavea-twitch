using Cavea.App.Bilder;
using Cavea.Core.Chat;
using Cavea.Core.Emotes;

namespace Cavea.App.Chat;

/// <summary>Baut aus Chat-Ereignissen die Zeilen-ViewModels samt Bildeinträgen und Namensfarbe.</summary>
public sealed class ChatZeilenFabrik
{
    private readonly IBildCache _bilder;

    /// <summary>Erzeugt die Fabrik.</summary>
    public ChatZeilenFabrik(IBildCache bilder) => _bilder = bilder;

    /// <summary>Anzeigename, bei abweichendem Login (z. B. nicht-lateinische Namen) mit Login in Klammern.</summary>
    public static string AnzeigeName(string login, string anzeigename)
    {
        if (string.IsNullOrWhiteSpace(anzeigename))
            return login;
        return string.Equals(anzeigename, login, StringComparison.OrdinalIgnoreCase) ? anzeigename : $"{anzeigename} ({login})";
    }

    /// <summary>Name für „@name“: der Anzeigename, wenn er nur in der Schreibung vom Login abweicht, sonst der Login.</summary>
    public static string Erwaehnungsname(string login, string anzeigename) =>
        string.Equals(anzeigename, login, StringComparison.OrdinalIgnoreCase) ? anzeigename : login;

    /// <summary>Lesbarer Name der Emote-Quelle.</summary>
    public static string QuellenName(EmoteQuelle quelle) => quelle switch
    {
        EmoteQuelle.Twitch => "Twitch",
        EmoteQuelle.SiebenTv => "7TV",
        EmoteQuelle.Bttv => "BTTV",
        EmoteQuelle.Ffz => "FFZ",
        _ => quelle.ToString(),
    };

    /// <summary>Erzeugt eine aufbereitete Chatnachricht.</summary>
    public NachrichtZeile Nachricht(ChatNachricht nachricht, IChatZeilenKontext kontext)
    {
        ArgumentNullException.ThrowIfNull(nachricht);
        var absender = nachricht.Absender;
        var badges = nachricht.Badges.Count == 0
            ? []
            : nachricht.Badges.Select(b => new BadgeAnzeige(b.Titel, _bilder.Holen(b.Bild2x))).ToArray();
        var fragmente = nachricht.Fragmente.Select(Fragment).ToArray();

        return new NachrichtZeile(
            nachricht,
            kontext,
            AnzeigeName(absender.Login, absender.Anzeigename),
            NamensFarbe.Fuer(absender.Farbe, absender.Login),
            badges,
            fragmente);
    }

    /// <summary>Erzeugt einen Chat-Hinweis mit Begleitnachricht.</summary>
    public HinweisZeile Hinweis(ChatHinweis hinweis, IChatZeilenKontext kontext)
    {
        ArgumentNullException.ThrowIfNull(hinweis);
        var begleitung = hinweis.Begleitnachricht is { } n ? Nachricht(n, kontext) : null;
        return new HinweisZeile(hinweis, kontext, begleitung);
    }

    /// <summary>Erzeugt eine Systemmeldung für den Chat-Verlauf.</summary>
    public static SystemZeile Systemzeile(string text, DateTimeOffset zeit, IChatZeilenKontext kontext) => new(text, kontext, zeit);

    private FragmentAnzeige Fragment(Fragment fragment) => fragment switch
    {
        TextFragment t => new TextAnzeige(t.Text),
        EmoteFragment e => Emote(e.Emote, e.Ueberlagerungen),
        ErwaehnungFragment m => new ErwaehnungAnzeige(m.Text, m.Login),
        LinkFragment l => new LinkAnzeige(l.Text, l.Ziel),
        _ => new TextAnzeige(string.Empty),
    };

    private EmoteAnzeige Emote(Emote emote, IReadOnlyList<Emote> ueberlagerungen) => new(
        emote.Name,
        $"{emote.Name}\n{QuellenName(emote.Quelle)}-Emote",
        _bilder.Holen(emote.Bild2x),
        ueberlagerungen.Count == 0 ? [] : ueberlagerungen.Select(u => Emote(u, [])).ToArray());
}
