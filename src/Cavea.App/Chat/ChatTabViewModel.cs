using System.Collections.ObjectModel;
using System.Net.Http;
using System.Windows.Input;
using Cavea.App.Bilder;
using Cavea.App.Infrastruktur;
using Cavea.Core.Chat;
using Cavea.Core.Emotes;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Chat;

/// <summary>Dienste, die alle Chat-Tabs gemeinsam nutzen.</summary>
public sealed record ChatTabDienste(
    IChatDienst Chat,
    ChatZeilenFabrik Fabrik,
    ChatDarstellung Darstellung,
    IZwischenablage Zwischenablage,
    IBrowserStarter Browser,
    IBildCache Bilder,
    TimeProvider Zeit,
    ILogger Logger);

/// <summary>Was ein Chat-Tab von seinem Chat-Bereich braucht.</summary>
public interface IChatTabUmgebung
{
    /// <summary>Maximale Zahl Zeilen je Chat-Tab (<c>Einstellungen.ChatPuffer</c>).</summary>
    int Puffer { get; }

    /// <summary>Öffnet die Nutzerkarte zu einem Chatter dieses Tabs.</summary>
    void NutzerkarteZeigen(ChatTabViewModel tab, string? nutzerId, string login, string anzeigename);

    /// <summary>Schließt diesen Chat-Tab (Kreuz, Kontextmenü, Strg+F4).</summary>
    void Schliessen(ChatTabViewModel tab);
}

/// <summary>
/// Ein geöffneter Kanal-Chat: Verlauf mit Puffergrenze, Eingabe mit Tab-Vervollständigung, Antwortmodus und
/// Emote-Auswahl. Jeder Chat-Tab ist genau ein Beitritt beim <see cref="IChatDienst"/>.
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden.</remarks>
public sealed partial class ChatTabViewModel : ObservableObject, IChatZeilenKontext
{
    /// <summary>Twitchs Grenze für eine Chatnachricht.</summary>
    public const int MaxZeichen = ChatRegeln.MaxZeichen;

    /// <summary>So viele zuletzt aktive Chatter merkt sich der Tab für die @-Vervollständigung.</summary>
    public const int MaxChatter = 300;

    /// <summary>Solange Auto-Scroll pausiert, darf der Verlauf bis auf dieses Vielfache des Puffers wachsen.</summary>
    public const int PausenFaktor = 2;

    private readonly ChatTabDienste _dienste;
    private readonly IChatTabUmgebung _umgebung;
    private readonly Dictionary<string, NachrichtZeile> _nachId = new(StringComparer.Ordinal);
    private readonly LinkedList<ChatNutzer> _chatter = new();
    private readonly Dictionary<string, LinkedListNode<ChatNutzer>> _chatterNachLogin = new(StringComparer.OrdinalIgnoreCase);
    private readonly TabVervollstaendiger _vervollstaendiger = new();
    private EmoteAuswahlViewModel? _emoteAuswahl;
    private bool _beigetreten;
    private bool _beitrittLaeuft;
    private bool _geschlossen;

    /// <param name="kanal">Kanal des Chats.</param>
    /// <param name="automatisch">Ob der Tab nur geöffnet wurde, weil der Chat einem Stream folgt.</param>
    public ChatTabViewModel(Kanal kanal, bool automatisch, ChatTabDienste dienste, IChatTabUmgebung umgebung)
    {
        Kanal = kanal;
        IstAutomatisch = automatisch;
        _dienste = dienste;
        _umgebung = umgebung;
    }

    /// <summary>Zugeordneter Twitch-Kanal.</summary>
    public Kanal Kanal { get; }

    /// <summary>Titel für die Anzeige.</summary>
    public string Titel => Kanal.Anzeigename;

    /// <summary>Verlauf, älteste Zeile zuerst.</summary>
    public ObservableCollection<ChatZeile> Zeilen { get; } = [];

    /// <summary>Gemeinsame Darstellungsoptionen der Chat-Zeilen.</summary>
    public ChatDarstellung Darstellung => _dienste.Darstellung;

    /// <summary>Folgt nur einem Stream und schließt mit ihm; ein manuell geöffneter Tab bleibt.</summary>
    [ObservableProperty]
    public partial bool IstAutomatisch { get; set; }

    /// <summary>Gibt an, ob der Tab aktiv ist.</summary>
    [ObservableProperty]
    public partial bool IstAktiv { get; set; }

    /// <summary>Der Nutzer hat hochgescrollt; neue Nachrichten werden gezählt statt angezeigt.</summary>
    [ObservableProperty]
    public partial bool IstAutoScrollPausiert { get; set; }

    /// <summary>Nachrichten, die während der Pause eingetroffen sind.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeueNachrichtenText))]
    public partial int NeueNachrichten { get; set; }

    /// <summary>Aktueller Text im Eingabefeld.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Zeichen), nameof(ZeichenText), nameof(IstZuLang))]
    [NotifyCanExecuteChangedFor(nameof(SendenCommand))]
    public partial string Eingabe { get; set; } = string.Empty;

    /// <summary>Gibt an, ob die Verbindung hergestellt ist.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Eingabehinweis))]
    [NotifyCanExecuteChangedFor(nameof(SendenCommand))]
    public partial bool IstVerbunden { get; set; }

    /// <summary>Nachricht, auf die die nächste Eingabe antwortet; null außerhalb des Antwortmodus.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Antworttext), nameof(IstImAntwortmodus))]
    [NotifyCanExecuteChangedFor(nameof(AntwortAbbrechenCommand))]
    public partial NachrichtZeile? AntwortAuf { get; set; }

    /// <summary>Aktive Chat-Modi, z. B. „Nur Emotes · Langsammodus 30 Sek.“, oder null.</summary>
    [ObservableProperty]
    public partial string? RaumModi { get; set; }

    /// <summary>Wird erhöht, wenn die Eingabe den Fokus bekommen soll (Antworten, Erwähnen, Emote eingefügt).</summary>
    [ObservableProperty]
    public partial int EingabeFokusAnfrage { get; set; }

    /// <summary>Anzahl der Zeichen im Eingabetext.</summary>
    public int Zeichen => ChatRegeln.Zeichen(Eingabe);

    /// <summary>Anzeigetext zur Zeichenanzahl und ihrer Obergrenze.</summary>
    public string ZeichenText => $"{Zeichen}/{MaxZeichen}";

    /// <summary>Gibt an, ob die Eingabe die Zeichenbegrenzung überschreitet.</summary>
    public bool IstZuLang => Zeichen > MaxZeichen;

    /// <summary>Anzeigetext zur Anzahl neuer Nachrichten.</summary>
    public string NeueNachrichtenText => NeueNachrichten switch
    {
        0 => "Neue Nachrichten ↓",
        1 => "1 neue Nachricht ↓",
        _ => $"{Anzeige.Zahl(NeueNachrichten)} neue Nachrichten ↓",
    };

    /// <summary>Gibt an, ob die Eingabe auf eine Nachricht antwortet.</summary>
    public bool IstImAntwortmodus => AntwortAuf is not null;

    /// <summary>Hinweistext im leeren Eingabefeld.</summary>
    public string Eingabehinweis => IstVerbunden ? $"Nachricht an #{Kanal.Login}" : "Chat ist nicht verbunden …";

    /// <summary>Vorschau der Nachricht, auf die geantwortet wird.</summary>
    public string? Antworttext => AntwortAuf is { } a ? $"Antwort an @{a.AnzeigeName}: {a.Nachricht.Rohtext}" : null;

    /// <summary>Emote-Auswahl dieses Kanals.</summary>
    public EmoteAuswahlViewModel EmoteAuswahl =>
        _emoteAuswahl ??= new EmoteAuswahlViewModel(() => _dienste.Chat.EmotesFuer(Kanal.Id), _dienste.Bilder, EmoteEinfuegen);

    /// <summary>Ob der Beitritt noch aussteht, etwa weil er beim letzten Versuch fehlschlug.</summary>
    internal bool BrauchtBeitritt => !_beigetreten && !_beitrittLaeuft && !_geschlossen;

    ICommand IChatZeilenKontext.AntwortenCommand => AntwortenCommand;

    ICommand IChatZeilenKontext.TextKopierenCommand => TextKopierenCommand;

    ICommand IChatZeilenKontext.ErwaehnenCommand => ErwaehnenCommand;

    ICommand IChatZeilenKontext.NutzerkarteCommand => NutzerkarteCommand;

    ICommand IChatZeilenKontext.LinkOeffnenCommand => LinkOeffnenCommand;

    /// <summary>Tritt dem Chat bei; ein Fehler erscheint als Systemzeile, der nächste Verbindungsaufbau versucht es erneut.</summary>
    internal async Task BeitretenAsync()
    {
        if (!BrauchtBeitritt)
            return;

        _beitrittLaeuft = true;
        try
        {
            await _dienste.Chat.BeitretenAsync(Kanal, CancellationToken.None);
            _beigetreten = true;
        }
        catch (Exception ex) when (ex is TwitchFehler or HttpRequestException)
        {
            _dienste.Logger.LogWarning(ex, "Beitritt zum Chat von {Kanal} fehlgeschlagen.", Kanal.Login);
            Systemzeile($"Beitritt zum Chat fehlgeschlagen: {Fehlertexte.Twitch(ex)}");
        }
        finally
        {
            _beitrittLaeuft = false;
        }

        // Während des Beitritts geschlossen: sofort wieder freigeben.
        if (_geschlossen && _beigetreten)
            await VerlassenAsync();
    }

    /// <summary>Gibt den Beitritt frei; danach nimmt der Tab nichts mehr an.</summary>
    internal async Task VerlassenAsync()
    {
        _geschlossen = true;
        _emoteAuswahl?.SchliessenCommand.Execute(null);
        if (!_beigetreten)
            return;

        _beigetreten = false;
        try
        {
            await _dienste.Chat.VerlassenAsync(Kanal.Id, CancellationToken.None);
        }
        catch (Exception ex) when (ex is TwitchFehler or HttpRequestException)
        {
            _dienste.Logger.LogWarning(ex, "Verlassen des Chats von {Kanal} fehlgeschlagen.", Kanal.Login);
        }
    }

    /// <summary>Übernimmt ein Bündel von Ereignissen dieses Kanals in Eingangsreihenfolge.</summary>
    internal void Verarbeiten(IReadOnlyList<ChatEreignis> ereignisse)
    {
        if (_geschlossen)
            return;

        // Kommen in einem Bündel mehr Zeilen, als der Puffer fasst, die ältesten gar nicht erst erzeugen.
        var zeilenEreignisse = ereignisse.Count(e => e is ChatNachricht or ChatHinweis or Systemmeldung || (e is ChatGeleert g && IstSperre(g)));
        var ueberspringen = IstAutoScrollPausiert ? 0 : Math.Max(0, zeilenEreignisse - Puffer);
        var hinzugefuegt = 0;

        bool Ueberspringen()
        {
            if (ueberspringen <= 0)
                return false;
            ueberspringen--;
            return true;
        }

        foreach (var ereignis in ereignisse)
        {
            switch (ereignis)
            {
                case ChatNachricht nachricht:
                    ChatterMerken(nachricht.Absender);
                    if (!Ueberspringen())
                    {
                        Anhaengen(_dienste.Fabrik.Nachricht(nachricht, this));
                        hinzugefuegt++;
                    }

                    break;

                case ChatHinweis hinweis:
                    if (hinweis.Begleitnachricht is { } begleitung)
                        ChatterMerken(begleitung.Absender);
                    if (!Ueberspringen())
                    {
                        Anhaengen(_dienste.Fabrik.Hinweis(hinweis, this));
                        hinzugefuegt++;
                    }

                    break;

                case NachrichtGeloescht geloescht:
                    if (_nachId.TryGetValue(geloescht.NachrichtId, out var zeile))
                        zeile.IstGeloescht = true;
                    break;

                case ChatGeleert sperre when IstSperre(sperre):
                    NachrichtenVonMarkieren(sperre.NutzerId, sperre.NutzerLogin);
                    if (!Ueberspringen())
                    {
                        Anhaengen(ChatZeilenFabrik.Systemzeile(Sperrtext(sperre), sperre.Zeit, this));
                        hinzugefuegt++;
                    }

                    break;

                case ChatGeleert geleert:
                    Leeren();
                    Anhaengen(ChatZeilenFabrik.Systemzeile("Der Chat wurde von der Moderation geleert.", geleert.Zeit, this));
                    hinzugefuegt = 1;
                    break;

                case RaumStatus raum:
                    RaumModi = RaumText(raum);
                    break;

                case Systemmeldung meldung:
                    if (!Ueberspringen())
                    {
                        Anhaengen(ChatZeilenFabrik.Systemzeile(meldung.Text, meldung.Zeit, this));
                        hinzugefuegt++;
                    }

                    break;
            }
        }

        if (IstAutoScrollPausiert && hinzugefuegt > 0)
            NeueNachrichten += hinzugefuegt;

        Kuerzen();
    }

    /// <summary>Fügt eine Meldung der App als graue Zeile hinzu.</summary>
    public void Systemzeile(string text)
    {
        Anhaengen(ChatZeilenFabrik.Systemzeile(text, _dienste.Zeit.GetUtcNow(), this));
        if (IstAutoScrollPausiert)
            NeueNachrichten++;
        Kuerzen();
    }

    /// <summary>Tab-Vervollständigung für Emotes und, mit „@“, zuletzt aktive Chatter.</summary>
    public Vervollstaendigung? Vervollstaendigen(string text, int einfuegemarke, bool rueckwaerts) =>
        _vervollstaendiger.Weiter(text, einfuegemarke, rueckwaerts, KandidatenFuer);

    /// <summary>Beendet einen laufenden Vervollständigungsdurchlauf.</summary>
    public void VervollstaendigungZuruecksetzen() => _vervollstaendiger.Zuruecksetzen();

    /// <summary>Kandidaten für einen Wortanfang: „@…“ ergibt Chatter (zuletzt aktive zuerst), sonst Emotes.</summary>
    internal IReadOnlyList<string> KandidatenFuer(string wort)
    {
        if (wort.StartsWith('@'))
        {
            var anfang = wort[1..];
            return _chatter
                .Where(n => n.Login.StartsWith(anfang, StringComparison.OrdinalIgnoreCase)
                            || n.Anzeigename.StartsWith(anfang, StringComparison.OrdinalIgnoreCase))
                .Select(n => "@" + ChatZeilenFabrik.Erwaehnungsname(n.Login, n.Anzeigename))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return _dienste.Chat.EmotesFuer(Kanal.Id)
            .Select(e => e.Name)
            .Where(n => n.StartsWith(wort, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(n => n.StartsWith(wort, StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(n => n.Length)
            .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Letzte Nachrichten eines Nutzers in diesem Chat, älteste zuerst.</summary>
    internal IReadOnlyList<NachrichtZeile> LetzteNachrichtenVon(string? nutzerId, string login, int anzahl) =>
        AlleNachrichten()
            .Where(n => nutzerId is not null ? n.Absender.Id == nutzerId : string.Equals(n.Absender.Login, login, StringComparison.OrdinalIgnoreCase))
            .TakeLast(anzahl)
            .ToList();

    /// <summary>Hängt „@name “ an die Eingabe und fokussiert sie.</summary>
    public void NutzerErwaehnen(string login, string anzeigename)
    {
        var name = ChatZeilenFabrik.Erwaehnungsname(login, anzeigename);
        Eingabe = $"{Eingabe}{(Eingabe.Length == 0 || Eingabe.EndsWith(' ') ? string.Empty : " ")}@{name} ";
        EingabeFokusAnfrage++;
    }

    internal static string RaumText(RaumStatus raum)
    {
        var modi = new List<string>();
        if (raum.NurEmotes)
            modi.Add("Nur Emotes");
        if (raum.NurAbonnenten)
            modi.Add("Nur Abonnenten");
        if (raum.NurFollowerAb is { } follower)
            modi.Add(follower > TimeSpan.Zero ? $"Nur Follower (ab {Anzeige.Dauer(follower)})" : "Nur Follower");
        if (raum.Langsammodus is { } langsam && langsam > TimeSpan.Zero)
            modi.Add($"Langsammodus {Anzeige.Dauer(langsam)}");
        if (raum.Einzigartig)
            modi.Add("Nur einzigartige Nachrichten");
        return string.Join(" · ", modi);
    }

    /// <summary>Timeout oder Bann eines Nutzers statt Leeren des ganzen Chats.</summary>
    internal static bool IstSperre(ChatGeleert ereignis) => ereignis.NutzerId is not null || ereignis.NutzerLogin is not null;

    internal static string Sperrtext(ChatGeleert sperre)
    {
        var name = sperre.NutzerLogin ?? "Ein Nutzer";
        return sperre.Dauer is { } dauer
            ? $"{name} wurde für {Anzeige.Dauer(dauer)} gesperrt."
            : $"{name} wurde dauerhaft gebannt.";
    }

    private int Puffer => Math.Max(50, _umgebung.Puffer);

    [RelayCommand]
    private void Schliessen() => _umgebung.Schliessen(this);

    partial void OnIstAutoScrollPausiertChanged(bool value)
    {
        if (!value)
        {
            NeueNachrichten = 0;
            Kuerzen();
        }
    }

    partial void OnEingabeChanged(string value)
    {
        // Leere Eingabe beendet auch einen hängenden Vervollständigungsdurchlauf.
        if (value.Length == 0)
            _vervollstaendiger.Zuruecksetzen();
    }

    [RelayCommand(CanExecute = nameof(KannSenden))]
    private async Task SendenAsync()
    {
        var gesendet = Eingabe;
        var text = gesendet.Trim();
        if (text.Length == 0)
            return;

        try
        {
            await _dienste.Chat.SendenAsync(Kanal.Id, text, AntwortAuf?.Id, CancellationToken.None);

            // Was während des Sendens getippt wurde, bleibt stehen.
            if (Eingabe == gesendet)
                Eingabe = string.Empty;
            AntwortAuf = null;
            _vervollstaendiger.Zuruecksetzen();
        }
        catch (Exception ex) when (ex is TwitchFehler or HttpRequestException)
        {
            _dienste.Logger.LogWarning(ex, "Nachricht an {Kanal} wurde nicht gesendet.", Kanal.Login);
            Systemzeile($"Nachricht wurde nicht gesendet: {Fehlertexte.Twitch(ex)}");
        }
    }

    private bool KannSenden() => IstVerbunden && ChatRegeln.IstSendbar(Eingabe);

    [RelayCommand]
    private void Antworten(NachrichtZeile? zeile)
    {
        if (zeile is null)
            return;
        AntwortAuf = zeile;
        EingabeFokusAnfrage++;
    }

    /// <summary>Esc in der Eingabe beendet den Antwortmodus; ohne Antwortmodus bleibt Esc für das Fenster (Vollbild).</summary>
    [RelayCommand(CanExecute = nameof(IstImAntwortmodus))]
    private void AntwortAbbrechen() => AntwortAuf = null;

    [RelayCommand]
    private void TextKopieren(NachrichtZeile? zeile)
    {
        if (zeile is not null)
            _dienste.Zwischenablage.TextSetzen(zeile.Nachricht.Rohtext);
    }

    [RelayCommand]
    private void Erwaehnen(object? ziel)
    {
        switch (ziel)
        {
            case NachrichtZeile zeile:
                NutzerErwaehnen(zeile.Absender.Login, zeile.Absender.Anzeigename);
                break;
            case ChatNutzer nutzer:
                NutzerErwaehnen(nutzer.Login, nutzer.Anzeigename);
                break;
            case string login when !string.IsNullOrWhiteSpace(login):
                NutzerErwaehnen(login, login);
                break;
        }
    }

    [RelayCommand]
    private void Nutzerkarte(object? ziel)
    {
        switch (ziel)
        {
            case NachrichtZeile zeile:
                _umgebung.NutzerkarteZeigen(this, zeile.Absender.Id, zeile.Absender.Login, zeile.Absender.Anzeigename);
                break;
            case ChatNutzer nutzer:
                _umgebung.NutzerkarteZeigen(this, nutzer.Id, nutzer.Login, nutzer.Anzeigename);
                break;
            case string login when !string.IsNullOrWhiteSpace(login):
                var bekannt = _chatterNachLogin.TryGetValue(login, out var knoten) ? knoten.Value : null;
                _umgebung.NutzerkarteZeigen(this, bekannt?.Id, login, bekannt?.Anzeigename ?? login);
                break;
        }
    }

    [RelayCommand]
    private void LinkOeffnen(Uri? ziel)
    {
        if (ziel is not null)
            _dienste.Browser.Oeffnen(ziel);
    }

    [RelayCommand]
    private void NeueNachrichtenAnzeigen() => IstAutoScrollPausiert = false;

    private void EmoteEinfuegen(Emote emote)
    {
        Eingabe = $"{Eingabe}{(Eingabe.Length == 0 || Eingabe.EndsWith(' ') ? string.Empty : " ")}{emote.Name} ";
        EingabeFokusAnfrage++;
    }

    private void Anhaengen(ChatZeile zeile)
    {
        Zeilen.Add(zeile);
        switch (zeile)
        {
            case NachrichtZeile nachricht:
                _nachId[nachricht.Id] = nachricht;
                break;
            case HinweisZeile { Begleitnachricht: { } begleitung }:
                _nachId[begleitung.Id] = begleitung;
                break;
        }
    }

    private void Kuerzen()
    {
        var grenze = IstAutoScrollPausiert ? Puffer * PausenFaktor : Puffer;
        var ueberzaehlig = Zeilen.Count - grenze;
        for (var i = 0; i < ueberzaehlig; i++)
        {
            switch (Zeilen[0])
            {
                case NachrichtZeile nachricht:
                    _nachId.Remove(nachricht.Id);
                    break;
                case HinweisZeile { Begleitnachricht: { } begleitung }:
                    _nachId.Remove(begleitung.Id);
                    break;
            }

            Zeilen.RemoveAt(0);
        }
    }

    private void Leeren()
    {
        Zeilen.Clear();
        _nachId.Clear();
        NeueNachrichten = 0;
    }

    private void NachrichtenVonMarkieren(string? nutzerId, string? login)
    {
        foreach (var zeile in _nachId.Values)
        {
            var passt = nutzerId is not null
                ? zeile.Absender.Id == nutzerId
                : string.Equals(zeile.Absender.Login, login, StringComparison.OrdinalIgnoreCase);
            if (passt)
                zeile.IstGeloescht = true;
        }
    }

    private IEnumerable<NachrichtZeile> AlleNachrichten()
    {
        foreach (var zeile in Zeilen)
        {
            if (zeile is NachrichtZeile nachricht)
                yield return nachricht;
            else if (zeile is HinweisZeile { Begleitnachricht: { } begleitung })
                yield return begleitung;
        }
    }

    private void ChatterMerken(ChatNutzer nutzer)
    {
        if (string.IsNullOrEmpty(nutzer.Login))
            return;

        if (_chatterNachLogin.Remove(nutzer.Login, out var alt))
            _chatter.Remove(alt);

        _chatterNachLogin[nutzer.Login] = _chatter.AddFirst(nutzer);
        if (_chatter.Count > MaxChatter)
        {
            _chatterNachLogin.Remove(_chatter.Last!.Value.Login);
            _chatter.RemoveLast();
        }
    }
}
