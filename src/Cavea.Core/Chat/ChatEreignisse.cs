using Cavea.Core.Emotes;

namespace Cavea.Core.Chat;

/// <summary>Ein Chatter, wie er in Nachrichten auftaucht.</summary>
/// <param name="Farbe">Namensfarbe als „#RRGGBB“, null wenn der Nutzer keine gesetzt hat.</param>
public sealed record ChatNutzer(string Id, string Login, string Anzeigename, string? Farbe);

/// <summary>Eine Badge-Version mit Bildern, wie sie die Helix-API liefert.</summary>
public sealed record BadgeVersion(string Id, string Titel, Uri Bild1x, Uri Bild2x, Uri Bild4x);

/// <summary>Alle Versionen eines Badges (z. B. „subscriber“ mit 0, 3, 6, …).</summary>
public sealed record BadgeSatz(string SatzId, IReadOnlyList<BadgeVersion> Versionen);

/// <summary>Ein aufgelöstes Badge an einer Nachricht.</summary>
public sealed record Badge(string SatzId, string Version, string Titel, Uri Bild1x, Uri Bild2x);

/// <summary>Bezug einer Antwort auf eine frühere Nachricht.</summary>
public sealed record Antwortbezug(string NachrichtId, string NutzerLogin, string NutzerAnzeigename, string Text);

/// <summary>Teil des Nachrichtentexts nach der Zerlegung.</summary>
public abstract record Fragment;

public sealed record TextFragment(string Text) : Fragment;

/// <param name="Ueberlagerungen">Nullbreiten-Emotes, die über dieses Emote gelegt werden.</param>
public sealed record EmoteFragment(Emote Emote, IReadOnlyList<Emote> Ueberlagerungen) : Fragment;

/// <param name="Login">Erwähnter Login ohne „@“, kleingeschrieben.</param>
public sealed record ErwaehnungFragment(string Text, string Login) : Fragment;

public sealed record LinkFragment(string Text, Uri Ziel) : Fragment;

/// <summary>Alles, was der Chat eines Kanals liefert. <see cref="KanalId"/> ist die Twitch-ID des Kanals.</summary>
public abstract record ChatEreignis(string KanalId, DateTimeOffset Zeit);

/// <summary>Eine normale Chatnachricht.</summary>
/// <param name="IstHervorgehoben">Erwähnt den angemeldeten Nutzer oder enthält ein Hervorhebungswort.</param>
/// <param name="IstEigene">Vom angemeldeten Nutzer gesendet.</param>
/// <param name="IstPunkteHervorhebung">Per Kanalpunkte hervorgehobene Nachricht („Highlight my message“).</param>
/// <param name="Rohtext">Unzerlegter Text, z. B. zum Kopieren und für Antworten.</param>
public sealed record ChatNachricht(
    string Id,
    string KanalId,
    DateTimeOffset Zeit,
    ChatNutzer Absender,
    IReadOnlyList<Badge> Badges,
    IReadOnlyList<Fragment> Fragmente,
    string Rohtext,
    bool IstAktion,
    bool IstHervorgehoben,
    bool IstEigene,
    bool IstPunkteHervorhebung,
    int Bits,
    Antwortbezug? Antwort) : ChatEreignis(KanalId, Zeit);

/// <summary>Abo, Geschenk-Abo, Raid, Ankündigung usw. (IRC USERNOTICE).</summary>
/// <param name="Art">msg-id von Twitch, z. B. „sub“, „resub“, „subgift“, „raid“, „announcement“.</param>
/// <param name="Systemtext">Von Twitch formulierter Hinweistext.</param>
/// <param name="Begleitnachricht">Optionale Nachricht des Nutzers dazu.</param>
public sealed record ChatHinweis(
    string KanalId,
    DateTimeOffset Zeit,
    string Art,
    string Systemtext,
    ChatNachricht? Begleitnachricht) : ChatEreignis(KanalId, Zeit);

/// <summary>Eine einzelne Nachricht wurde gelöscht (CLEARMSG).</summary>
public sealed record NachrichtGeloescht(string KanalId, DateTimeOffset Zeit, string NachrichtId) : ChatEreignis(KanalId, Zeit);

/// <summary>Timeout oder Bann eines Nutzers (CLEARCHAT mit Nutzer) oder Leeren des ganzen Chats (ohne Nutzer).</summary>
/// <param name="Dauer">Timeout-Dauer; null bei Bann oder Leeren.</param>
public sealed record ChatGeleert(string KanalId, DateTimeOffset Zeit, string? NutzerId, string? NutzerLogin, TimeSpan? Dauer) : ChatEreignis(KanalId, Zeit);

/// <summary>Modi des Chatraums (ROOMSTATE).</summary>
public sealed record RaumStatus(
    string KanalId,
    DateTimeOffset Zeit,
    bool NurEmotes,
    bool NurAbonnenten,
    TimeSpan? NurFollowerAb,
    TimeSpan? Langsammodus,
    bool Einzigartig) : ChatEreignis(KanalId, Zeit);

/// <summary>Meldung von Twitch (NOTICE) oder der App selbst, etwa „Nachricht konnte nicht gesendet werden“.</summary>
public sealed record Systemmeldung(string KanalId, DateTimeOffset Zeit, string Text) : ChatEreignis(KanalId, Zeit);
