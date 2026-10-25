using System.Windows.Input;
using System.Windows.Media;
using Cavea.App.Bilder;
using Cavea.App.Infrastruktur;
using Cavea.Core.Chat;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cavea.App.Chat;

/// <summary>Gemeinsame Darstellungsoptionen aller Chat-Zeilen; eine Änderung erreicht alle sichtbaren Zeilen.</summary>
public sealed partial class ChatDarstellung : ObservableObject
{
    [ObservableProperty]
    public partial bool ZeitstempelAnzeigen { get; set; } = true;
}

/// <summary>Was eine Chat-Zeile für Kontextmenü und Klicks braucht; umgesetzt vom Chat-Tab.</summary>
public interface IChatZeilenKontext
{
    ChatDarstellung Darstellung { get; }

    /// <summary>Parameter: <see cref="NachrichtZeile"/>.</summary>
    ICommand AntwortenCommand { get; }

    /// <summary>Parameter: <see cref="NachrichtZeile"/>.</summary>
    ICommand TextKopierenCommand { get; }

    /// <summary>Parameter: <see cref="NachrichtZeile"/>, <see cref="ChatNutzer"/> oder Login.</summary>
    ICommand ErwaehnenCommand { get; }

    /// <summary>Parameter: <see cref="NachrichtZeile"/>, <see cref="ChatNutzer"/> oder Login.</summary>
    ICommand NutzerkarteCommand { get; }

    /// <summary>Parameter: <see cref="Uri"/>.</summary>
    ICommand LinkOeffnenCommand { get; }
}

/// <summary>Eine Zeile im Chat-Verlauf.</summary>
public abstract class ChatZeile : ObservableObject
{
    protected ChatZeile(IChatZeilenKontext kontext, DateTimeOffset zeit)
    {
        Kontext = kontext;
        Zeit = zeit;
        Zeitstempel = zeit.ToLocalTime().ToString("HH:mm", Anzeige.Kultur);
    }

    public IChatZeilenKontext Kontext { get; }

    public DateTimeOffset Zeit { get; }

    /// <summary>Uhrzeit für die optionale Zeitstempel-Spalte.</summary>
    public string Zeitstempel { get; }

    /// <summary>Vorlesbarer Text für Screenreader.</summary>
    public abstract string Barrierefreitext { get; }
}

/// <summary>Eine Chatnachricht, fertig zerlegt für die Anzeige.</summary>
public sealed partial class NachrichtZeile : ChatZeile
{
    public NachrichtZeile(
        ChatNachricht nachricht,
        IChatZeilenKontext kontext,
        string anzeigeName,
        Color nameFarbe,
        IReadOnlyList<BadgeAnzeige> badges,
        IReadOnlyList<FragmentAnzeige> fragmente)
        : base(kontext, nachricht.Zeit)
    {
        Nachricht = nachricht;
        AnzeigeName = anzeigeName;
        NameFarbe = nameFarbe;
        Badges = badges;
        Fragmente = fragmente;
        Antwortzeile = nachricht.Antwort is { } a ? $"↪ @{a.NutzerAnzeigename}: {a.Text}" : null;
    }

    public ChatNachricht Nachricht { get; }

    public string Id => Nachricht.Id;

    public ChatNutzer Absender => Nachricht.Absender;

    /// <summary>Anzeigename, bei abweichendem Login mit Login in Klammern.</summary>
    public string AnzeigeName { get; }

    /// <summary>Für dunklen Hintergrund aufgehellte Namensfarbe.</summary>
    public Color NameFarbe { get; }

    public IReadOnlyList<BadgeAnzeige> Badges { get; }

    public IReadOnlyList<FragmentAnzeige> Fragmente { get; }

    /// <summary>Bezugszeile „↪ @name: text“ bei Antworten, sonst null.</summary>
    public string? Antwortzeile { get; }

    public bool IstAktion => Nachricht.IstAktion;

    public bool IstHervorgehoben => Nachricht.IstHervorgehoben;

    public bool IstPunkteHervorhebung => Nachricht.IstPunkteHervorhebung;

    public bool IstEigene => Nachricht.IstEigene;

    /// <summary>Von Moderation gelöscht oder durch Timeout/Bann des Absenders entfernt.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Barrierefreitext))]
    public partial bool IstGeloescht { get; set; }

    public override string Barrierefreitext =>
        $"{Zeitstempel} {AnzeigeName}: {Nachricht.Rohtext}{(IstGeloescht ? " (gelöscht)" : string.Empty)}";
}

/// <summary>Abo, Raid, Ankündigung usw., optional mit Begleitnachricht.</summary>
public sealed class HinweisZeile : ChatZeile
{
    public HinweisZeile(ChatHinweis hinweis, IChatZeilenKontext kontext, NachrichtZeile? begleitnachricht)
        : base(kontext, hinweis.Zeit)
    {
        Art = hinweis.Art;
        Systemtext = hinweis.Systemtext;
        Begleitnachricht = begleitnachricht;
    }

    /// <summary>msg-id von Twitch, z. B. „sub“ oder „raid“.</summary>
    public string Art { get; }

    public string Systemtext { get; }

    public NachrichtZeile? Begleitnachricht { get; }

    public override string Barrierefreitext =>
        Begleitnachricht is null ? Systemtext : $"{Systemtext} {Begleitnachricht.Barrierefreitext}";
}

/// <summary>Meldung von Twitch oder der App, grau dargestellt.</summary>
public sealed class SystemZeile : ChatZeile
{
    public SystemZeile(string text, IChatZeilenKontext kontext, DateTimeOffset zeit)
        : base(kontext, zeit) => Text = text;

    public string Text { get; }

    public override string Barrierefreitext => Text;
}

/// <summary>Ein Teil des Nachrichtentexts für die Anzeige.</summary>
public abstract record FragmentAnzeige;

/// <summary>Einfacher Text.</summary>
public sealed record TextAnzeige(string Text) : FragmentAnzeige;

/// <summary>Emote als Bild.</summary>
/// <param name="Beschreibung">Tooltip mit Name und Quelle.</param>
/// <param name="Ueberlagerungen">Nullbreiten-Emotes, die über dieses Emote gelegt werden.</param>
public sealed record EmoteAnzeige(string Name, string Beschreibung, BildEintrag Bild, IReadOnlyList<EmoteAnzeige> Ueberlagerungen) : FragmentAnzeige;

/// <summary>Fette, klickbare Erwähnung; öffnet die Nutzerkarte.</summary>
/// <param name="Login">Erwähnter Login ohne „@“.</param>
public sealed record ErwaehnungAnzeige(string Text, string Login) : FragmentAnzeige;

/// <summary>Klickbarer Link; öffnet sich im Standardbrowser.</summary>
public sealed record LinkAnzeige(string Text, Uri Ziel) : FragmentAnzeige;

/// <summary>Badge mit Titel für den Tooltip.</summary>
public sealed record BadgeAnzeige(string Titel, BildEintrag Bild);
