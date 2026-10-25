using System.Globalization;
using Cavea.Core.Chat.Irc;
using Cavea.Core.Twitch;

namespace Cavea.Core.Chat;

/// <summary>Der angemeldete Nutzer, wie ihn der Chat braucht.</summary>
internal sealed record EigenerNutzer(string Id, string Login, string Anzeigename);

/// <summary>Alles, was die Abbildung über den Kanal einer IRC-Nachricht wissen muss.</summary>
/// <param name="KanalId">Ersatz, wenn die Nachricht keinen <c>room-id</c>-Tag trägt (USERSTATE, NOTICE).</param>
internal sealed record ChatKontext(
    string KanalId,
    BadgeTabelle KanalBadges,
    BadgeTabelle GlobaleBadges,
    EmoteTabelle TwitchEmotes,
    EmoteTabelle DrittanbieterEmotes,
    EigenerNutzer? Ich,
    Hervorhebung Hervorhebung);

/// <summary>Bildet IRC-Nachrichten auf Chat-Ereignisse ab; reine Funktionen ohne Netz und Zustand.</summary>
internal static class ChatAbbildung
{
    private const string AktionAnfang = "\u0001ACTION";

    /// <summary>PRIVMSG → <see cref="ChatNachricht"/>.</summary>
    public static ChatNachricht Nachricht(IrcNachricht nachricht, ChatKontext kontext, DateTimeOffset jetzt)
    {
        var (volltext, istAktion) = AktionAuspacken(nachricht.Text ?? "");
        var rohtext = volltext;
        var login = nachricht.TagMitWert("login") ?? nachricht.Absender ?? "";
        var absender = new ChatNutzer(
            nachricht.Tag("user-id") ?? "",
            login,
            nachricht.TagMitWert("display-name") ?? login,
            nachricht.TagMitWert("color"));

        Antwortbezug? antwort = null;
        var ueberspringen = 0;
        if (nachricht.TagMitWert("reply-parent-msg-id") is { } elternId)
        {
            var elternLogin = nachricht.Tag("reply-parent-user-login") ?? "";
            var elternName = nachricht.TagMitWert("reply-parent-display-name") ?? elternLogin;
            antwort = new Antwortbezug(elternId, elternLogin, elternName, nachricht.Tag("reply-parent-msg-body") ?? "");

            // Twitch stellt Antworten „@name “ voran; der Bezug wird ohnehin gezeigt. Die Emote-Positionen zählen
            // dagegen ab dem Anfang des vollen Texts, deshalb überspringt die Zerlegung den Präfix nur.
            if (AntwortPraefix(volltext, elternName, elternLogin) is { } praefix)
            {
                ueberspringen = NachrichtenZerleger.Codepoints(praefix);
                rohtext = volltext[praefix.Length..];
            }
        }

        var ich = kontext.Ich;
        var istEigene = ich is not null && string.Equals(absender.Id, ich.Id, StringComparison.Ordinal);
        var antwortAufMich = ich is not null && antwort is not null && string.Equals(antwort.NutzerLogin, ich.Login, StringComparison.OrdinalIgnoreCase);

        return new ChatNachricht(
            nachricht.Tag("id") ?? "",
            KanalId(nachricht, kontext),
            Zeit(nachricht, jetzt),
            absender,
            BadgeTabelle.Aufloesen(nachricht.Tag("badges"), kontext.KanalBadges, kontext.GlobaleBadges),
            NachrichtenZerleger.Zerlegen(volltext, nachricht.Tag("emotes"), ueberspringen, kontext.TwitchEmotes, kontext.DrittanbieterEmotes, twitchNachName: false),
            rohtext,
            istAktion,
            IstHervorgehoben: !istEigene && (antwortAufMich || kontext.Hervorhebung.Trifft(rohtext)),
            istEigene,
            IstPunkteHervorhebung: nachricht.Tag("msg-id") == "highlighted-message",
            Bits: int.TryParse(nachricht.Tag("bits"), NumberStyles.None, CultureInfo.InvariantCulture, out var bits) ? bits : 0,
            antwort);
    }

    /// <summary>USERNOTICE → <see cref="ChatHinweis"/> mit Systemtext und optionaler Begleitnachricht.</summary>
    public static ChatHinweis Hinweis(IrcNachricht nachricht, ChatKontext kontext, DateTimeOffset jetzt)
    {
        var systemtext = (nachricht.Tag("system-msg") ?? "").ReplaceLineEndings(" ").Trim();
        var begleitnachricht = string.IsNullOrEmpty(nachricht.Text) ? null : Nachricht(nachricht, kontext, jetzt);
        return new ChatHinweis(KanalId(nachricht, kontext), Zeit(nachricht, jetzt), nachricht.Tag("msg-id") ?? "", systemtext, begleitnachricht);
    }

    /// <summary>CLEARMSG → <see cref="NachrichtGeloescht"/>; null ohne <c>target-msg-id</c>.</summary>
    public static NachrichtGeloescht? Geloescht(IrcNachricht nachricht, ChatKontext kontext, DateTimeOffset jetzt) =>
        nachricht.TagMitWert("target-msg-id") is { } id
            ? new NachrichtGeloescht(KanalId(nachricht, kontext), Zeit(nachricht, jetzt), id)
            : null;

    /// <summary>CLEARCHAT → <see cref="ChatGeleert"/>: mit Nutzer Timeout oder Bann, ohne Nutzer der ganze Chat.</summary>
    public static ChatGeleert Geleert(IrcNachricht nachricht, ChatKontext kontext, DateTimeOffset jetzt)
    {
        TimeSpan? dauer = int.TryParse(nachricht.Tag("ban-duration"), NumberStyles.None, CultureInfo.InvariantCulture, out var sekunden)
            ? TimeSpan.FromSeconds(sekunden)
            : null;
        return new ChatGeleert(
            KanalId(nachricht, kontext),
            Zeit(nachricht, jetzt),
            nachricht.TagMitWert("target-user-id"),
            string.IsNullOrEmpty(nachricht.Text) ? null : nachricht.Text,
            dauer);
    }

    /// <summary>
    /// ROOMSTATE → <see cref="RaumStatus"/>. Nach einer Änderung schickt Twitch nur den geänderten Tag;
    /// die übrigen Werte kommen aus <paramref name="bisher"/>.
    /// </summary>
    public static RaumStatus Raum(IrcNachricht nachricht, ChatKontext kontext, RaumStatus? bisher, DateTimeOffset jetzt)
    {
        var basis = bisher ?? new RaumStatus(kontext.KanalId, jetzt, false, false, null, null, false);
        return basis with
        {
            KanalId = KanalId(nachricht, kontext),
            Zeit = Zeit(nachricht, jetzt),
            NurEmotes = Schalter(nachricht, "emote-only") ?? basis.NurEmotes,
            NurAbonnenten = Schalter(nachricht, "subs-only") ?? basis.NurAbonnenten,
            Einzigartig = Schalter(nachricht, "r9k") ?? basis.Einzigartig,
            NurFollowerAb = Zahl(nachricht, "followers-only") is { } minuten
                ? minuten < 0 ? null : TimeSpan.FromMinutes(minuten)
                : basis.NurFollowerAb,
            Langsammodus = Zahl(nachricht, "slow") is { } sekunden
                ? sekunden <= 0 ? null : TimeSpan.FromSeconds(sekunden)
                : basis.Langsammodus,
        };
    }

    /// <summary>NOTICE → <see cref="Systemmeldung"/>.</summary>
    public static Systemmeldung Meldung(IrcNachricht nachricht, ChatKontext kontext, DateTimeOffset jetzt) =>
        new(KanalId(nachricht, kontext), jetzt, nachricht.Text ?? "");

    /// <summary>
    /// Baut die eigene Nachricht nach: Twitch spiegelt sie nicht zurück, sondern schickt nach dem Senden ein USERSTATE
    /// mit Farbe, Badges, Anzeigename und der Id der Nachricht (<c>id</c>-Tag).
    /// </summary>
    public static ChatNachricht EigeneNachricht(
        IrcNachricht userState, string gesendet, Antwortbezug? antwort, ChatKontext kontext, DateTimeOffset jetzt)
    {
        var ich = kontext.Ich ?? throw new InvalidOperationException("Eigene Nachrichten gibt es nur mit Anmeldung.");
        var istAktion = gesendet.StartsWith("/me ", StringComparison.Ordinal);
        var text = istAktion ? gesendet[4..] : gesendet;
        var absender = new ChatNutzer(ich.Id, ich.Login, userState.TagMitWert("display-name") ?? ich.Anzeigename, userState.TagMitWert("color"));

        return new ChatNachricht(
            userState.Tag("id") ?? "",
            kontext.KanalId,
            jetzt,
            absender,
            BadgeTabelle.Aufloesen(userState.Tag("badges"), kontext.KanalBadges, kontext.GlobaleBadges),
            NachrichtenZerleger.Zerlegen(text, emotesTag: null, 0, kontext.TwitchEmotes, kontext.DrittanbieterEmotes, twitchNachName: true),
            text,
            istAktion,
            IstHervorgehoben: false,
            IstEigene: true,
            IstPunkteHervorhebung: false,
            Bits: 0,
            antwort);
    }

    private static (string Text, bool IstAktion) AktionAuspacken(string text)
    {
        if (!text.StartsWith(AktionAnfang, StringComparison.Ordinal))
            return (text, false);

        // Twitch zählt Emote-Positionen ab dem Text hinter „\u0001ACTION “.
        var innen = text[AktionAnfang.Length..];
        if (innen.StartsWith(' '))
            innen = innen[1..];
        if (innen.EndsWith('\u0001'))
            innen = innen[..^1];
        return (innen, true);
    }

    private static string? AntwortPraefix(string text, string anzeigename, string login)
    {
        foreach (var name in new[] { anzeigename, login })
        {
            if (name.Length == 0)
                continue;
            var praefix = $"@{name} ";
            if (text.StartsWith(praefix, StringComparison.OrdinalIgnoreCase))
                return text[..praefix.Length];
        }

        return null;
    }

    private static string KanalId(IrcNachricht nachricht, ChatKontext kontext) => nachricht.TagMitWert("room-id") ?? kontext.KanalId;

    private static DateTimeOffset Zeit(IrcNachricht nachricht, DateTimeOffset jetzt) =>
        Zeitstempel.AusUnixMillisekunden(nachricht.Tag("tmi-sent-ts")) ?? jetzt;

    private static bool? Schalter(IrcNachricht nachricht, string tag) => nachricht.Tag(tag) switch
    {
        "1" => true,
        "0" => false,
        _ => null,
    };

    private static int? Zahl(IrcNachricht nachricht, string tag) =>
        int.TryParse(nachricht.Tag(tag), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var zahl) ? zahl : null;
}
