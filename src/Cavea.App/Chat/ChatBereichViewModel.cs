using System.Collections.ObjectModel;
using Cavea.App.Anmeldung;
using Cavea.App.Bilder;
using Cavea.App.Infrastruktur;
using Cavea.App.Streams;
using Cavea.Core.Chat;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Chat;

/// <summary>
/// Der Chat-Bereich: Chat-Tabs, Verbindungszustand, Andockseite, Größe und Sichtbarkeit. Der Chat folgt dem
/// Stream im Vordergrund bzw. der ausgewählten Kachel; der Stream folgt nie dem Chat.
/// </summary>
/// <remarks>
/// Nur auf dem UI-Thread verwenden; Ereignisse des Chat-Dienstes werden gebündelt hierher gebracht.
/// <see cref="Dispose"/> meldet nur ab und darf auf einem Pool-Thread laufen.
/// </remarks>
public sealed partial class ChatBereichViewModel : ObservableObject, IChatTabUmgebung, INutzerkartenAktionen, IDisposable
{
    /// <summary>Kleinste sinnvolle Größe des Chat-Bereichs.</summary>
    public const double MindestGroesse = 220;

    private readonly IChatDienst _chat;
    private readonly ITwitchAnmeldung _anmeldung;
    private readonly IApiAnmeldung _apiAnmeldung;
    private readonly IEinstellungen _einstellungen;
    private readonly IHelixClient _helix;
    private readonly IDialogDienst _dialoge;
    private readonly IKanalOeffner _kanalOeffner;
    private readonly IUiThread _ui;
    private readonly ILogger<ChatBereichViewModel> _logger;
    private readonly ChatTabDienste _tabDienste;
    private readonly ChatEreignisBuendler _buendler;
    private CancellationTokenSource? _nutzerkarteAbbruch;
    private bool _gestartet;
    private int _entsorgt;
    private bool _uebernimmtEinstellungen;

    /// <summary>Initialisiert den Chat-Bereich mit seinen Diensten.</summary>
    public ChatBereichViewModel(
        IChatDienst chat,
        ITwitchAnmeldung anmeldung,
        IApiAnmeldung apiAnmeldung,
        IEinstellungen einstellungen,
        ChatZeilenFabrik fabrik,
        ChatDarstellung darstellung,
        IBildCache bilder,
        IHelixClient helix,
        IDialogDienst dialoge,
        IKanalOeffner kanalOeffner,
        IZwischenablage zwischenablage,
        IBrowserStarter browser,
        IUiThread ui,
        TimeProvider zeit,
        ILogger<ChatBereichViewModel> logger)
    {
        _chat = chat;
        _anmeldung = anmeldung;
        _apiAnmeldung = apiAnmeldung;
        _einstellungen = einstellungen;
        _helix = helix;
        _dialoge = dialoge;
        _kanalOeffner = kanalOeffner;
        _ui = ui;
        _logger = logger;
        _tabDienste = new ChatTabDienste(chat, fabrik, darstellung, zwischenablage, browser, bilder, zeit, logger);
        _buendler = new ChatEreignisBuendler(zeit, ui, BuendelVerarbeiten);
    }

    /// <summary>Geöffnete Tabs des Bereichs.</summary>
    public ObservableCollection<ChatTabViewModel> Tabs { get; } = [];

    /// <summary>Aktuell ausgewählter Tab des Bereichs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HatTabs))]
    public partial ChatTabViewModel? AktiverTab { get; set; }

    /// <summary>Gibt an, ob ein Tab im Bereich vorhanden ist.</summary>
    public bool HatTabs => Tabs.Count > 0;

    /// <summary>Aktueller Zustand der Chat-Verbindung.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IstVerbunden), nameof(VerbindungText), nameof(Hinweis))]
    public partial VerbindungsZustand Verbindung { get; set; }

    /// <summary>Ob eine API-Anmeldung besteht; ohne sie bleibt der Chat gesperrt und zeigt einen „Anmelden“-Link.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hinweis))]
    [NotifyCanExecuteChangedFor(nameof(AnmeldenCommand))]
    public partial bool IstAngemeldet { get; set; }

    /// <summary>Hinweis über den Chat-Tabs, solange der Chat nicht verbunden ist; sonst null.</summary>
    public string? Hinweis => !IstAngemeldet
        ? "Der Chat braucht eine Twitch-Anmeldung."
        : IstVerbunden ? null : VerbindungText;

    /// <summary>Gibt an, ob die Verbindung hergestellt ist.</summary>
    public bool IstVerbunden => Verbindung == VerbindungsZustand.Verbunden;

    /// <summary>Anzeigetext zum Zustand der Chat-Verbindung.</summary>
    public string VerbindungText => Verbindung switch
    {
        VerbindungsZustand.Verbunden => "Chat verbunden",
        VerbindungsZustand.Verbindet => "Chat verbindet …",
        VerbindungsZustand.WiederVerbinden => "Chat-Verbindung verloren – neuer Versuch läuft …",
        _ => "Chat getrennt",
    };

    /// <summary>Gibt an, ob der Chat-Bereich sichtbar ist.</summary>
    [ObservableProperty]
    public partial bool IstSichtbar { get; set; } = true;

    /// <summary>Seite, an der der Chat-Bereich angedockt ist.</summary>
    [ObservableProperty]
    public partial Andockseite Andockseite { get; set; } = Andockseite.Rechts;

    /// <summary>Breite (links/rechts) bzw. Höhe (oben/unten) in geräteunabhängigen Pixeln.</summary>
    [ObservableProperty]
    public partial double Groesse { get; set; } = 340;

    /// <summary>Aktuell angezeigte Nutzerkarte.</summary>
    [ObservableProperty]
    public partial NutzerkarteViewModel? Nutzerkarte { get; set; }

    /// <summary>Gibt an, ob die Nutzerkarte geöffnet ist.</summary>
    [ObservableProperty]
    public partial bool IstNutzerkarteOffen { get; set; }

    /// <summary>Alle Andockseiten für Menüs.</summary>
    public IReadOnlyList<Andockseite> Andockseiten { get; } = Enum.GetValues<Andockseite>();

    int IChatTabUmgebung.Puffer => _einstellungen.Aktuell.ChatPuffer;

    /// <summary>Meldet die Ereignisse an und übernimmt Einstellungen und Verbindungszustand.</summary>
    public void Starten()
    {
        if (_gestartet)
            return;
        _gestartet = true;

        _chat.EreignisEmpfangen += BeiEreignis;
        _chat.ZustandGeaendert += BeiZustandGeaendert;
        _anmeldung.ZugangGeaendert += BeiZugangGeaendert;
        _einstellungen.Geaendert += BeiEinstellungenGeaendert;
        EinstellungenUebernehmen();
        ZustandUebernehmen();
    }

    /// <summary>Öffnet bzw. aktiviert den Chat-Tab des Kanals im Vordergrund; null lässt den Chat unverändert.</summary>
    public void Folgen(Kanal? kanal)
    {
        if (kanal is null)
            return;
        AktiverTab = TabFuer(kanal.Id) ?? TabHinzufuegen(kanal, automatisch: true);
    }

    /// <summary>Öffnet einen Chat-Tab, der unabhängig von Streams offen bleibt.</summary>
    public ChatTabViewModel TabOeffnen(Kanal kanal)
    {
        ArgumentNullException.ThrowIfNull(kanal);
        var tab = TabFuer(kanal.Id);
        if (tab is not null)
            tab.IstAutomatisch = false;
        else
            tab = TabHinzufuegen(kanal, automatisch: false);

        AktiverTab = tab;
        return tab;
    }

    /// <summary>Der letzte Stream dieses Kanals wurde geschlossen: ein nur mitgeöffneter Chat-Tab schließt mit.</summary>
    public void StreamGeschlossen(string kanalId)
    {
        if (TabFuer(kanalId) is { IstAutomatisch: true } tab)
            TabSchliessen(tab);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _entsorgt, 1) != 0)
            return;

        _chat.EreignisEmpfangen -= BeiEreignis;
        _chat.ZustandGeaendert -= BeiZustandGeaendert;
        _anmeldung.ZugangGeaendert -= BeiZugangGeaendert;
        _einstellungen.Geaendert -= BeiEinstellungenGeaendert;
        _buendler.Dispose();
        var abbruch = Interlocked.Exchange(ref _nutzerkarteAbbruch, null);
        abbruch?.Cancel();
        abbruch?.Dispose();
    }

    void IChatTabUmgebung.NutzerkarteZeigen(ChatTabViewModel tab, string? nutzerId, string login, string anzeigename)
    {
        _nutzerkarteAbbruch?.Cancel();
        _nutzerkarteAbbruch?.Dispose();
        _nutzerkarteAbbruch = new CancellationTokenSource();

        var karte = new NutzerkarteViewModel(
            nutzerId, login, anzeigename, tab.LetzteNachrichtenVon(nutzerId, login, 20), _helix, _tabDienste.Bilder, this, _logger);
        Nutzerkarte = karte;
        IstNutzerkarteOffen = true;
        karte.LadenAsync(_nutzerkarteAbbruch.Token).OhneWarten(_logger, "Nutzerkarte laden");
    }

    void IChatTabUmgebung.Schliessen(ChatTabViewModel tab) => TabSchliessen(tab);

    void INutzerkartenAktionen.Fluestern(string login, string anzeigename)
    {
        IstNutzerkarteOffen = false;
        _dialoge.FluesternZeigen(login, anzeigename);
    }

    void INutzerkartenAktionen.KanalOeffnen(Kanal kanal)
    {
        IstNutzerkarteOffen = false;
        _kanalOeffner.Oeffnen(kanal);
    }

    void INutzerkartenAktionen.Erwaehnen(string login, string anzeigename)
    {
        IstNutzerkarteOffen = false;
        AktiverTab?.NutzerErwaehnen(login, anzeigename);
    }

    [RelayCommand]
    private void TabSchliessen(ChatTabViewModel? tab)
    {
        tab ??= AktiverTab;
        if (tab is null)
            return;

        var index = Tabs.IndexOf(tab);
        if (index < 0)
            return;

        // Erst den Nachbarn aktivieren, dann entfernen: Die gebundene Tab-Leiste setzt ihre Auswahl sonst auf null.
        var warAktiv = AktiverTab == tab;
        var nachbar = Tabs.Count == 1 ? null : Tabs[index + 1 < Tabs.Count ? index + 1 : index - 1];
        if (warAktiv)
            AktiverTab = nachbar;
        Tabs.RemoveAt(index);
        if (warAktiv && AktiverTab != nachbar)
            AktiverTab = nachbar;
        tab.IstAktiv = false;
        OnPropertyChanged(nameof(HatTabs));
        tab.VerlassenAsync().OhneWarten(_logger, $"Chat von {tab.Kanal.Login} verlassen");
    }

    [RelayCommand(CanExecute = nameof(KannAnmelden))]
    private async Task AnmeldenAsync() => await _apiAnmeldung.AnmeldenAsync();

    private bool KannAnmelden() => !IstAngemeldet;

    [RelayCommand]
    private void ChatOeffnen()
    {
        var kanal = _dialoge.KanalAbfragen("Chat öffnen", "Kanal, dessen Chat zusätzlich geöffnet werden soll:");
        if (kanal is not null)
            TabOeffnen(kanal);
    }

    [RelayCommand]
    private void SichtbarkeitUmschalten() => IstSichtbar = !IstSichtbar;

    [RelayCommand]
    private void AndockseiteSetzen(Andockseite seite) => Andockseite = seite;

    partial void OnAktiverTabChanged(ChatTabViewModel? oldValue, ChatTabViewModel? newValue)
    {
        // Ein verlassener Tab liest beim Zurückkehren wieder am Ende weiter.
        if (oldValue is not null)
        {
            oldValue.IstAktiv = false;
            oldValue.IstAutoScrollPausiert = false;
        }

        if (newValue is not null)
            newValue.IstAktiv = true;
    }

    partial void OnIstSichtbarChanged(bool value)
    {
        if (!_uebernimmtEinstellungen && _gestartet && _einstellungen.Aktuell.ChatSichtbar != value)
            Speichern(e => e with { ChatSichtbar = value }, "Sichtbarkeit des Chats speichern");
    }

    partial void OnAndockseiteChanged(Andockseite value)
    {
        if (!_uebernimmtEinstellungen && _gestartet && _einstellungen.Aktuell.ChatAndockseite != value)
            Speichern(e => e with { ChatAndockseite = value }, "Andockseite speichern");
    }

    partial void OnGroesseChanged(double value)
    {
        if (!_uebernimmtEinstellungen && _gestartet && Math.Abs(_einstellungen.Aktuell.ChatGroesse - value) >= 1)
            Speichern(e => e with { ChatGroesse = value }, "Größe des Chats speichern");
    }

    private void Speichern(Func<Einstellungen, Einstellungen> aenderung, string vorgang) =>
        SpeichernAsync(aenderung, vorgang).OhneWarten(_logger, vorgang);

    /// <summary>Speichert eine Änderung; scheitert das Schreiben (erwartbar, etwa Datei gesperrt), erscheint eine Meldung.</summary>
    private async Task SpeichernAsync(Func<Einstellungen, Einstellungen> aenderung, string vorgang)
    {
        try
        {
            await _einstellungen.AendernAsync(aenderung, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "{Vorgang} ist fehlgeschlagen.", vorgang);
            _dialoge.Fehler("Einstellungen", Fehlertexte.MitVorgang($"{vorgang} ist fehlgeschlagen", ex));
        }
    }

    private ChatTabViewModel? TabFuer(string kanalId) => Tabs.FirstOrDefault(t => t.Kanal.Id == kanalId);

    private ChatTabViewModel TabHinzufuegen(Kanal kanal, bool automatisch)
    {
        var tab = new ChatTabViewModel(kanal, automatisch, _tabDienste, this) { IstVerbunden = IstVerbunden };
        Tabs.Add(tab);
        OnPropertyChanged(nameof(HatTabs));
        tab.BeitretenAsync().OhneWarten(_logger, $"Chat von {kanal.Login} beitreten");
        return tab;
    }

    private void BeiEreignis(object? sender, ChatEreignis ereignis) => _buendler.Hinzufuegen(ereignis);

    private void BeiZustandGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(ZustandUebernehmen);

    private void BeiEinstellungenGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(EinstellungenUebernehmen);

    private void BeiZugangGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(ZustandUebernehmen);

    private void ZustandUebernehmen()
    {
        IstAngemeldet = _anmeldung.Zustand == AnmeldeZustand.Angemeldet;
        Verbindung = _chat.Zustand;
        foreach (var tab in Tabs)
        {
            tab.IstVerbunden = IstVerbunden;
            if (IstVerbunden && tab.BrauchtBeitritt)
                tab.BeitretenAsync().OhneWarten(_logger, $"Chat von {tab.Kanal.Login} erneut beitreten");
        }
    }

    private void EinstellungenUebernehmen()
    {
        var aktuell = _einstellungen.Aktuell;
        _uebernimmtEinstellungen = true;
        try
        {
            IstSichtbar = aktuell.ChatSichtbar;
            Andockseite = aktuell.ChatAndockseite;
            Groesse = Math.Max(MindestGroesse, aktuell.ChatGroesse);
            _tabDienste.Darstellung.ZeitstempelAnzeigen = aktuell.ZeitstempelAnzeigen;
        }
        finally
        {
            _uebernimmtEinstellungen = false;
        }
    }

    internal void BuendelVerarbeiten(IReadOnlyList<ChatEreignis> buendel)
    {
        foreach (var gruppe in buendel.GroupBy(e => e.KanalId, StringComparer.Ordinal))
        {
            var tab = TabFuer(gruppe.Key);

            // Meldungen ohne bekannten Kanal (z. B. globale Hinweise) zeigt der aktive Tab.
            if (tab is null)
            {
                foreach (var meldung in gruppe.OfType<Systemmeldung>())
                    AktiverTab?.Systemzeile(meldung.Text);
                continue;
            }

            tab.Verarbeiten(gruppe.ToList());
        }
    }
}
