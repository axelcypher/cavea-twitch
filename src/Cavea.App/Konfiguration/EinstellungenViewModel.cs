using System.ComponentModel;
using System.Net.Http;
using Cavea.App.Anmeldung;
using Cavea.App.Infrastruktur;
using Cavea.App.Updates;
using Cavea.App.Web;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Einstellungen;
using Cavea.Core.Twitch;
using Cavea.Core.Updates;
using Cavea.Core.Yamtrack;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LautstaerkeBereich = Cavea.Core.Einstellungen.Lautstaerke;

namespace Cavea.App.Konfiguration;

/// <summary>Auswahl der Andockseite mit deutscher Beschriftung.</summary>
public sealed record AndockseiteOption(Andockseite Wert, string Name);

/// <summary>Auswahl des Multiview-Layouts mit deutscher Beschriftung.</summary>
public sealed record LayoutOption(MultiviewLayout Wert, string Name);

/// <summary>Schnellwahl der Updates: aus, nur Releases oder auch Vorabversionen.</summary>
public enum UpdateAuswahl
{
    Aus,
    Releases,
    Vorabversionen,
}

/// <summary>
/// Einstellungsfenster: Twitch (Client-ID, API- und Web-Anmeldung), Wiedergabe, Chat, Tracking, Yamtrack, Updates und
/// Zugangsdaten (Windows-Tresor). Gespeichert wird ausschließlich über <see cref="IEinstellungen.AendernAsync"/>.
/// </summary>
/// <remarks>
/// <see cref="Fehler"/> enthält nur Eingabefehler und sperrt das Speichern; Fehler beim Speichern oder Ab- und
/// Anmelden stehen getrennt in <see cref="SpeicherFehler"/> und <see cref="AbmeldeFehler"/>.
/// </remarks>
public sealed partial class EinstellungenViewModel : DialogViewModel, IDisposable
{
    /// <summary>Kleinster und größter erlaubter Chat-Puffer.</summary>
    public const int MinPuffer = 50;

    /// <summary>Maximale Anzahl gepufferter Chatnachrichten.</summary>
    public const int MaxPuffer = 5000;

    private readonly IEinstellungen _einstellungen;
    private readonly ITwitchAnmeldung _anmeldung;
    private readonly IApiAnmeldung _apiAnmeldung;
    private readonly IYamtrackScrobbler _yamtrack;
    private readonly IDialogDienst _dialoge;
    private readonly IUiThread _ui;
    private readonly ILogger<EinstellungenViewModel> _logger;
    private readonly string? _bisherigeClientId;
    private readonly Zugangsvorgaben _vorgaben;
    private readonly IWindowsStart _windowsStart;

    /// <summary>Initialisiert die bearbeitbaren Anwendungseinstellungen.</summary>
    public EinstellungenViewModel(
        IEinstellungen einstellungen,
        ITwitchAnmeldung anmeldung,
        IApiAnmeldung apiAnmeldung,
        WebAnmeldungsStatus webAnmeldung,
        IYamtrackScrobbler yamtrack,
        ZugangsvorgabenQuelle vorgaben,
        IAnmeldedaten anmeldedaten,
        IAnmeldedatenSchreiber schreiber,
        IWindowsStart windowsStart,
        IUpdateDienst updates,
        IBrowserStarter browser,
        TimeProvider zeit,
        IDialogDienst dialoge,
        IUiThread ui,
        ILogger<EinstellungenViewModel> logger)
    {
        _einstellungen = einstellungen;
        _anmeldung = anmeldung;
        _apiAnmeldung = apiAnmeldung;
        _yamtrack = yamtrack;
        _vorgaben = vorgaben.Aktuell;
        _windowsStart = windowsStart;
        _dialoge = dialoge;
        _ui = ui;
        _logger = logger;
        WebAnmeldung = webAnmeldung;

        var e = einstellungen.Aktuell;
        _bisherigeClientId = e.TwitchClientId;
        ClientId = e.TwitchClientId ?? string.Empty;
        ClientIdVerweis = e.TwitchClientIdVerweis ?? string.Empty;
        YamtrackAdresseVerweis = e.YamtrackAdresseVerweis ?? string.Empty;
        YamtrackTokenVerweis = e.YamtrackTokenVerweis ?? string.Empty;
        StreamlinkPfad = e.StreamlinkPfad;
        Qualitaet = e.Qualitaet;
        NiedrigeLatenz = e.NiedrigeLatenz;
        Lautstaerke = LautstaerkeBereich.Begrenzen(e.Lautstaerke);
        AutostartStumm = e.AutostartStumm;
        MitWindowsStarten = windowsStart.IstEingerichtet;
        DurchscheinenderHintergrund = e.DurchscheinenderHintergrund;
        StandardLayout = Layouts.FirstOrDefault(o => o.Wert == e.StandardLayout) ?? Layouts[0];
        ChatAndockseite = Andockseiten.FirstOrDefault(o => o.Wert == e.ChatAndockseite) ?? Andockseiten[1];
        ZeitstempelAnzeigen = e.ZeitstempelAnzeigen;
        Hervorhebungen = string.Join(Environment.NewLine, e.Hervorhebungen);
        ChatPuffer = e.ChatPuffer.ToString(Anzeige.Kultur);
        TrackingAktiv = e.TrackingAktiv;
        VordergrundPlatzAktiv = e.VordergrundPlatzAktiv;
        YamtrackAktiv = e.YamtrackAktiv;
        YamtrackAdresse = e.YamtrackAdresse ?? string.Empty;
        YamtrackToken = string.Empty;
        HatYamtrackToken = yamtrack.HatToken;
        UpdateAuswahl = !e.UpdatesAktiv ? UpdateAuswahl.Aus : e.UpdateKanal == UpdateKanal.Vorabversionen ? UpdateAuswahl.Vorabversionen : UpdateAuswahl.Releases;
        UpdateIntervall = e.UpdateIntervallStunden.ToString(Anzeige.Kultur);
        Updates = new UpdateStatusViewModel(updates, ui, browser, zeit, logger);
        Zugangsdaten = new ZugangsdatenViewModel(einstellungen, anmeldedaten, schreiber, dialoge, logger);

        _anmeldung.ZugangGeaendert += BeiZugangGeaendert;
        Validieren();
    }

    /// <summary>Die Status-Karte der Updates (wirkt sofort, unabhängig vom Speichern).</summary>
    public UpdateStatusViewModel Updates { get; }

    /// <summary>Der Bereich „Zugangsdaten“ (wirkt sofort, unabhängig vom Speichern).</summary>
    public ZugangsdatenViewModel Zugangsdaten { get; }

    /// <summary>Schnellwahl der Updates; wird mit „Speichern“ übernommen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdatesAus), nameof(UpdatesReleases), nameof(UpdatesVorabversionen))]
    public partial UpdateAuswahl UpdateAuswahl { get; set; }

    /// <summary>Karte „Aus“ der Schnellwahl.</summary>
    public bool UpdatesAus
    {
        get => UpdateAuswahl == UpdateAuswahl.Aus;
        set
        {
            if (value)
                UpdateAuswahl = UpdateAuswahl.Aus;
        }
    }

    /// <summary>Karte „Releases“ der Schnellwahl.</summary>
    public bool UpdatesReleases
    {
        get => UpdateAuswahl == UpdateAuswahl.Releases;
        set
        {
            if (value)
                UpdateAuswahl = UpdateAuswahl.Releases;
        }
    }

    /// <summary>Karte „Vorabversionen“ der Schnellwahl.</summary>
    public bool UpdatesVorabversionen
    {
        get => UpdateAuswahl == UpdateAuswahl.Vorabversionen;
        set
        {
            if (value)
                UpdateAuswahl = UpdateAuswahl.Vorabversionen;
        }
    }

    /// <summary>Stunden zwischen zwei Prüfungen (Eingabe).</summary>
    [ObservableProperty]
    public partial string UpdateIntervall { get; set; }

    /// <summary>Status und Anmelden der Web-Anmeldung.</summary>
    public WebAnmeldungsStatus WebAnmeldung { get; }

    /// <summary>Verfügbare Andockseiten für den Chat-Bereich.</summary>
    public IReadOnlyList<AndockseiteOption> Andockseiten { get; } =
    [
        new(Andockseite.Links, "Links"),
        new(Andockseite.Rechts, "Rechts"),
        new(Andockseite.Oben, "Oben"),
        new(Andockseite.Unten, "Unten"),
    ];

    /// <summary>Verfügbare Layouts für neue Multiviews.</summary>
    public IReadOnlyList<LayoutOption> Layouts { get; } =
    [
        new(MultiviewLayout.Fokus, "Fokus (ein großer Stream, kleine Kacheln daneben)"),
        new(MultiviewLayout.Raster, "Raster (gleich große Kacheln)"),
    ];

    /// <summary>Gängige Streamlink-Qualitäten; eigene Angaben wie „720p60,best“ sind ebenfalls möglich.</summary>
    public IReadOnlyList<string> Qualitaeten { get; } = ["best", "1080p60", "1080p", "720p60", "720p", "480p", "360p", "160p", "audio_only", "worst"];

    /// <summary>Client-ID der Twitch-Anwendung.</summary>
    [ObservableProperty]
    public partial string ClientId { get; set; }

    /// <summary>Ob die Client-ID aus der Windows-Anmeldeinformationsverwaltung kommt; dann lässt sie sich nur dort ändern.</summary>
    public bool ClientIdVorgegeben => _vorgaben.TwitchClientId is not null;

    /// <summary>Hinweis unter der vorgegebenen Client-ID.</summary>
    public string ClientIdVorgabeText => VorgabeText(_vorgaben.Herkunft(Zugang.TwitchClientId));

    /// <summary>
    /// Eigener Verweis auf den Tresor für die Client-ID (<c>vault:&lt;mount&gt;/&lt;pfad&gt;#&lt;FELD&gt;</c> oder
    /// <c>credman:&lt;name&gt;</c>, siehe <see cref="Zugangsverweis.Lesen"/>); leer heißt Standard.
    /// </summary>
    [ObservableProperty]
    public partial string ClientIdVerweis { get; set; }

    /// <summary>Eigener Verweis für die Yamtrack-Adresse; leer heißt Standard.</summary>
    [ObservableProperty]
    public partial string YamtrackAdresseVerweis { get; set; }

    /// <summary>Eigener Verweis für das Yamtrack-Token; leer heißt Standard.</summary>
    [ObservableProperty]
    public partial string YamtrackTokenVerweis { get; set; }

    /// <summary>Erklärung unter den Verweisfeldern.</summary>
    public const string VerweisHinweis =
        "Leer: Standard-Eintrag, den Castellan aus Vault füllt. Eigener Pfad: vault:<mount>/<pfad>#<FELD> (credman:apps/<pfad>/<FELD> gilt genauso), ein beliebiger, von Hand gepflegter Eintrag: credman:<Name>. Gilt nach einem Neustart.";

    /// <summary>Platzhalter des leeren Verweisfelds der Client-ID.</summary>
    public static string ClientIdStandardText => StandardText(Zugang.TwitchClientId);

    /// <summary>Platzhalter des leeren Verweisfelds der Yamtrack-Adresse.</summary>
    public static string YamtrackAdresseStandardText => StandardText(Zugang.YamtrackAdresse);

    /// <summary>Platzhalter des leeren Verweisfelds des Yamtrack-Tokens.</summary>
    public static string YamtrackTokenStandardText => StandardText(Zugang.YamtrackToken);

    /// <summary>Ob die Yamtrack-Adresse aus der Windows-Anmeldeinformationsverwaltung kommt.</summary>
    public bool YamtrackAdresseVorgegeben => _vorgaben.YamtrackAdresse is not null;

    /// <summary>Hinweis unter der vorgegebenen Yamtrack-Adresse.</summary>
    public string YamtrackAdresseVorgabeText => VorgabeText(_vorgaben.Herkunft(Zugang.YamtrackAdresse));

    /// <summary>Ob das Yamtrack-Token aus der Windows-Anmeldeinformationsverwaltung kommt.</summary>
    public bool YamtrackTokenVorgegeben => _vorgaben.YamtrackToken is not null;

    /// <summary>Pfad zur ausführbaren Streamlink-Datei.</summary>
    [ObservableProperty]
    public partial string StreamlinkPfad { get; set; }

    /// <summary>Bevorzugte Wiedergabequalität.</summary>
    [ObservableProperty]
    public partial string Qualitaet { get; set; }

    /// <summary>Gibt an, ob Wiedergabe mit niedriger Latenz aktiviert ist.</summary>
    [ObservableProperty]
    public partial bool NiedrigeLatenz { get; set; }

    /// <summary>Lautstärke der Stream-Wiedergabe.</summary>
    [ObservableProperty]
    public partial int Lautstaerke { get; set; }

    /// <summary>Ob Streams, die der Autostart öffnet, stumm beginnen.</summary>
    [ObservableProperty]
    public partial bool AutostartStumm { get; set; }

    /// <summary>Ob Cavea nach der Anmeldung bei Windows startet; steht in Windows, nicht in den Einstellungen.</summary>
    [ObservableProperty]
    public partial bool MitWindowsStarten { get; set; }

    /// <summary>Ob Fenster den durchscheinenden Hintergrund bekommen (wirkt beim nächsten Start).</summary>
    [ObservableProperty]
    public partial bool DurchscheinenderHintergrund { get; set; }

    /// <summary>Layout, mit dem neue Multiviews beginnen.</summary>
    [ObservableProperty]
    public partial LayoutOption StandardLayout { get; set; }

    /// <summary>Ausgewählte Andockseite des Chat-Bereichs.</summary>
    [ObservableProperty]
    public partial AndockseiteOption ChatAndockseite { get; set; }

    /// <summary>Gibt an, ob Zeitstempel im Chat angezeigt werden.</summary>
    [ObservableProperty]
    public partial bool ZeitstempelAnzeigen { get; set; }

    /// <summary>Hervorhebungswörter, eines je Zeile (Komma trennt ebenfalls).</summary>
    [ObservableProperty]
    public partial string Hervorhebungen { get; set; }

    /// <summary>Eingegebene Anzahl zu puffernder Chatnachrichten.</summary>
    [ObservableProperty]
    public partial string ChatPuffer { get; set; }

    /// <summary>Gibt an, ob das Kanalpunkte-Tracking aktiviert ist.</summary>
    [ObservableProperty]
    public partial bool TrackingAktiv { get; set; }

    /// <summary>Gibt an, ob der Vordergrund einen Tracking-Platz erhält.</summary>
    [ObservableProperty]
    public partial bool VordergrundPlatzAktiv { get; set; }

    /// <summary>Ob die gesehenen Minuten an Yamtrack gemeldet werden.</summary>
    [ObservableProperty]
    public partial bool YamtrackAktiv { get; set; }

    /// <summary>Adresse der eigenen Yamtrack-Instanz.</summary>
    [ObservableProperty]
    public partial string YamtrackAdresse { get; set; }

    /// <summary>
    /// Neu eingegebenes Token (aus der PasswordBox); leer heißt „gespeichertes Token behalten“. Nur im Speicher,
    /// gespeichert wird es DPAPI-verschlüsselt über den Scrobbler.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(YamtrackTokenText))]
    public partial string YamtrackToken { get; set; }

    /// <summary>Ob bereits ein Token gespeichert ist.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(YamtrackTokenText))]
    [NotifyCanExecuteChangedFor(nameof(YamtrackTokenEntfernenCommand))]
    public partial bool HatYamtrackToken { get; private set; }

    /// <summary>Hinweis unter dem Token-Feld.</summary>
    public string YamtrackTokenText => YamtrackTokenVorgegeben
        ? VorgabeText(_vorgaben.Herkunft(Zugang.YamtrackToken))
        : !string.IsNullOrWhiteSpace(YamtrackToken)
        ? "Neues Token wird beim Speichern verschlüsselt abgelegt."
        : HatYamtrackToken
            ? "Ein Token ist verschlüsselt gespeichert. Leer lassen, um es zu behalten."
            : "Noch kein Token gespeichert. Es ist dasselbe Token wie für die Mediaserver-Webhooks in Yamtrack.";

    /// <summary>
    /// Eingeschaltetes Yamtrack ohne Adresse oder Token: welche Einträge im Windows-Tresor noch fehlen; sonst null.
    /// </summary>
    [ObservableProperty]
    public partial string? YamtrackTresorHinweis { get; private set; }

    /// <summary>Ergebnis von „Verbindung testen“.</summary>
    [ObservableProperty]
    public partial string? YamtrackPruefText { get; private set; }

    /// <summary>Ob der letzte Test erfolgreich war (sonst Warnfarbe).</summary>
    [ObservableProperty]
    public partial bool YamtrackPruefungOk { get; private set; }

    /// <summary>Erster Eingabefehler; solange er besteht, lässt sich nicht speichern.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SpeichernCommand))]
    public partial string? Fehler { get; private set; }

    /// <summary>Fehler beim letzten Speichern; sperrt das erneute Speichern nicht.</summary>
    [ObservableProperty]
    public partial string? SpeicherFehler { get; private set; }

    /// <summary>Fehler beim letzten Ab- oder Anmelden der API-Anmeldung; sperrt das Speichern nicht.</summary>
    [ObservableProperty]
    public partial string? AbmeldeFehler { get; private set; }

    /// <summary>Anzeigetext zum Anmeldestatus.</summary>
    public string AnmeldungText => _anmeldung.Zustand switch
    {
        AnmeldeZustand.Angemeldet => $"Angemeldet als {_anmeldung.Zugang?.Anzeigename ?? _anmeldung.Zugang?.Login}",
        AnmeldeZustand.Abgelaufen => "Anmeldung abgelaufen",
        _ => "Nicht angemeldet",
    };

    /// <summary>Gibt an, ob die Twitch-Anmeldung besteht.</summary>
    public bool IstAngemeldet => _anmeldung.Zustand == AnmeldeZustand.Angemeldet;

    /// <summary>Gibt an, ob „Anmelden“ statt „Abmelden“ angeboten wird.</summary>
    public bool IstAbgemeldet => !IstAngemeldet;

    /// <summary>Zerlegt die Eingabe der Hervorhebungswörter.</summary>
    public static IReadOnlyList<string> WoerterZerlegen(string text) =>
        (text ?? string.Empty)
            .Split(['\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <inheritdoc />
    public void Dispose()
    {
        _anmeldung.ZugangGeaendert -= BeiZugangGeaendert;
        Updates.Dispose();
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(ClientId) or nameof(ChatPuffer) or nameof(StreamlinkPfad) or nameof(Qualitaet)
            or nameof(YamtrackAktiv) or nameof(YamtrackAdresse) or nameof(YamtrackToken) or nameof(HatYamtrackToken) or nameof(UpdateIntervall)
            or nameof(ClientIdVerweis) or nameof(YamtrackAdresseVerweis) or nameof(YamtrackTokenVerweis))
            Validieren();
    }

    [RelayCommand(CanExecute = nameof(IstGueltig))]
    private async Task SpeichernAsync()
    {
        Validieren();
        if (Fehler is not null)
            return;

        var clientId = ClientId.Trim();
        var puffer = int.Parse(ChatPuffer.Trim(), Anzeige.Kultur);
        var woerter = WoerterZerlegen(Hervorhebungen);
        var yamtrackAdresse = string.IsNullOrWhiteSpace(YamtrackAdresse) ? null : YamtrackAdresse.Trim();
        var updateIntervall = int.Parse(UpdateIntervall.Trim(), Anzeige.Kultur);
        var updateAuswahl = UpdateAuswahl;
        SpeicherFehler = null;
        try
        {
            // Eingeschaltet jedes Mal: So zeigt der Eintrag auch nach einem Umzug von Cavea auf die laufende Cavea.exe.
            if (MitWindowsStarten || _windowsStart.IstEingerichtet)
                _windowsStart.Einrichten(MitWindowsStarten);

            // Erst das Token, dann die Einstellungen: Der Scrobbler beginnt beim Einschalten sofort mit beidem.
            if (!string.IsNullOrWhiteSpace(YamtrackToken))
                await _yamtrack.TokenSpeichernAsync(YamtrackToken, CancellationToken.None);

            await _einstellungen.AendernAsync(
                e => e with
                {
                    TwitchClientId = clientId,
                    TwitchClientIdVerweis = Zugangsverweis.Bereinigen(ClientIdVerweis, Zugangstabelle.TwitchClientId.Standard),
                    YamtrackAdresseVerweis = Zugangsverweis.Bereinigen(YamtrackAdresseVerweis, Zugangstabelle.YamtrackAdresse.Standard),
                    YamtrackTokenVerweis = Zugangsverweis.Bereinigen(YamtrackTokenVerweis, Zugangstabelle.YamtrackToken.Standard),
                    StreamlinkPfad = StreamlinkPfad.Trim(),
                    Qualitaet = Qualitaet.Trim(),
                    NiedrigeLatenz = NiedrigeLatenz,
                    Lautstaerke = LautstaerkeBereich.Begrenzen(Lautstaerke),
                    AutostartStumm = AutostartStumm,
                    StandardLayout = StandardLayout.Wert,
                    DurchscheinenderHintergrund = DurchscheinenderHintergrund,
                    ChatAndockseite = ChatAndockseite.Wert,
                    ZeitstempelAnzeigen = ZeitstempelAnzeigen,
                    Hervorhebungen = woerter,
                    ChatPuffer = puffer,
                    TrackingAktiv = TrackingAktiv,
                    VordergrundPlatzAktiv = VordergrundPlatzAktiv,
                    YamtrackAktiv = YamtrackAktiv,
                    YamtrackAdresse = yamtrackAdresse,
                    UpdatesAktiv = updateAuswahl != UpdateAuswahl.Aus,
                    // „Aus“ behält den Kanal, damit das Wiedereinschalten dort weitermacht.
                    UpdateKanal = updateAuswahl switch
                    {
                        UpdateAuswahl.Releases => UpdateKanal.Stabil,
                        UpdateAuswahl.Vorabversionen => UpdateKanal.Vorabversionen,
                        _ => e.UpdateKanal,
                    },
                    UpdateIntervallStunden = updateIntervall,
                },
                CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _logger.LogError(ex, "Einstellungen ließen sich nicht speichern.");
            SpeicherFehler = Fehlertexte.MitVorgang("Die Einstellungen ließen sich nicht speichern", ex);
            return;
        }

        Schliessen(true);

        // Tokens gehören zur Client-ID; mit einer neuen ID ist eine neue Anmeldung nötig.
        if (IstAngemeldet && !string.Equals(_bisherigeClientId, clientId, StringComparison.Ordinal)
            && _dialoge.Bestaetigen("Client-ID geändert", "Mit der neuen Client-ID ist eine neue Anmeldung bei Twitch nötig. Jetzt abmelden und neu anmelden?")
            && await AbmeldenAusfuehrenAsync())
            await _apiAnmeldung.AnmeldenAsync();
    }

    private bool IstGueltig() => Fehler is null;

    [RelayCommand]
    private void Abbrechen() => Schliessen(false);

    [RelayCommand(CanExecute = nameof(IstAngemeldet))]
    private async Task AbmeldenAsync() => await AbmeldenAusfuehrenAsync();

    private async Task<bool> AbmeldenAusfuehrenAsync()
    {
        AbmeldeFehler = null;
        try
        {
            await _anmeldung.AbmeldenAsync(CancellationToken.None);
            return true;
        }
        catch (Exception ex) when (ex is TwitchFehler or HttpRequestException or IOException)
        {
            _logger.LogWarning(ex, "Abmelden fehlgeschlagen.");
            AbmeldeFehler = Fehlertexte.MitVorgang("Abmelden fehlgeschlagen", ex);
            return false;
        }
        finally
        {
            AnmeldungAktualisieren();
        }
    }

    [RelayCommand(CanExecute = nameof(IstAbgemeldet))]
    private async Task AnmeldenAsync()
    {
        AbmeldeFehler = null;
        await _apiAnmeldung.AnmeldenAsync();
        AnmeldungAktualisieren();
    }

    [RelayCommand]
    private async Task YamtrackTestenAsync()
    {
        YamtrackPruefText = "Verbindung wird geprüft …";
        YamtrackPruefungOk = false;
        try
        {
            var pruefung = await _yamtrack.VerbindungTestenAsync(YamtrackAdresse, YamtrackToken, CancellationToken.None);
            YamtrackPruefungOk = pruefung.Erfolgreich;
            YamtrackPruefText = pruefung.Meldung;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Yamtrack-Verbindungstest fehlgeschlagen.");
            YamtrackPruefText = Fehlertexte.MitVorgang("Der Test ist fehlgeschlagen", ex);
        }
    }

    private bool KannYamtrackTokenEntfernen() => HatYamtrackToken && !YamtrackTokenVorgegeben;

    private static string VorgabeText(string? ziel) =>
        $"Steht im Windows-Tresor unter „{ziel}“ und lässt sich nur dort ändern (Einstellungen › Zugangsdaten).";

    /// <summary>Platzhalter eines leeren Verweisfelds: die Vault-Quelle des Standards, <c>Standard: apps/&lt;pfad&gt;#&lt;FELD&gt;</c>.</summary>
    /// <remarks>Den Tresor-Namen mit <c>/</c> zeigt nur der Bereich „Zugangsdaten“.</remarks>
    private static string StandardText(Zugang zugang) => $"Standard: {Zugangstabelle.Eintrag(zugang).Standard.Anzeige}";

    [RelayCommand(CanExecute = nameof(KannYamtrackTokenEntfernen))]
    private async Task YamtrackTokenEntfernenAsync()
    {
        try
        {
            await _yamtrack.TokenSpeichernAsync(null, CancellationToken.None);
            HatYamtrackToken = false;
            YamtrackPruefText = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Yamtrack-Token ließ sich nicht löschen.");
            YamtrackPruefText = Fehlertexte.MitVorgang("Das Token ließ sich nicht löschen", ex);
            YamtrackPruefungOk = false;
        }
    }

    [RelayCommand]
    private void StreamlinkSuchen()
    {
        var pfad = _dialoge.DateiWaehlen("streamlink.exe auswählen", "Streamlink (streamlink.exe)|streamlink.exe|Programme (*.exe)|*.exe", StreamlinkPfad);
        if (pfad is not null)
            StreamlinkPfad = pfad;
    }

    private void Validieren()
    {
        YamtrackTresorHinweis = YamtrackTresorHinweisBerechnen();
        Fehler = EinrichtungViewModel.ClientIdPruefen(ClientId)
            ?? (string.IsNullOrWhiteSpace(StreamlinkPfad) ? "Bitte den Streamlink-Pfad angeben (oder „streamlink“ für die Suche im PATH)." : null)
            ?? (string.IsNullOrWhiteSpace(Qualitaet) ? "Bitte eine Standardqualität angeben, z. B. „best“." : null)
            ?? (int.TryParse(ChatPuffer?.Trim(), System.Globalization.NumberStyles.Integer, Anzeige.Kultur, out var puffer) && puffer is >= MinPuffer and <= MaxPuffer
                ? null
                : $"Der Chat-Puffer muss eine Zahl zwischen {MinPuffer} und {MaxPuffer} sein.")
            ?? VerweisPruefen("Client-ID", ClientIdVerweis)
            ?? YamtrackPruefen()
            ?? VerweisPruefen("Yamtrack-Adresse", YamtrackAdresseVerweis)
            ?? VerweisPruefen("Yamtrack-Token", YamtrackTokenVerweis)
            ?? (int.TryParse(UpdateIntervall?.Trim(), System.Globalization.NumberStyles.Integer, Anzeige.Kultur, out var stunden)
                && stunden is >= UpdateQuelle.MinIntervallStunden and <= UpdateQuelle.MaxIntervallStunden
                ? null
                : $"Der Abstand der Update-Prüfungen muss eine Zahl zwischen {UpdateQuelle.MinIntervallStunden} und {UpdateQuelle.MaxIntervallStunden} Stunden sein.");
    }

    private static string? VerweisPruefen(string feld, string? verweis) =>
        Zugangsverweis.Pruefen(verweis) is { } fehler ? $"Tresor-Eintrag für {feld}: {fehler}" : null;

    /// <summary>Eingeschaltet braucht Yamtrack eine gültige Adresse und ein Token; ausgeschaltet darf beides fehlen.</summary>
    /// <remarks>
    /// Eingeschaltet dürfen Adresse und Token leer bleiben: Dann kommen sie aus dem Windows-Tresor (Standard oder eigener
    /// Verweis), und <see cref="YamtrackTresorHinweis"/> nennt die noch fehlenden Einträge.
    /// </remarks>
    private string? YamtrackPruefen()
    {
        return !string.IsNullOrWhiteSpace(YamtrackAdresse) && Cavea.Core.Yamtrack.YamtrackAdresse.Lesen(YamtrackAdresse) is null
            ? "Bitte eine gültige Yamtrack-Adresse angeben, etwa https://yamtrack.example.org."
            : null;
    }

    private string? YamtrackTresorHinweisBerechnen()
    {
        if (!YamtrackAktiv)
            return null;

        var fehlend = new List<string>();
        if (string.IsNullOrWhiteSpace(YamtrackAdresse))
            fehlend.Add(Zugangstexte.Fehlt(FeldVerweis(Zugang.YamtrackAdresse, YamtrackAdresseVerweis)));
        if (!HatYamtrackToken && string.IsNullOrWhiteSpace(YamtrackToken))
            fehlend.Add(Zugangstexte.Fehlt(FeldVerweis(Zugang.YamtrackToken, YamtrackTokenVerweis)));
        return fehlend.Count == 0
            ? null
            : string.Join(" ", fehlend) + " Cavea liest die Einträge beim nächsten Start; bis dahin meldet es nichts an Yamtrack.";
    }

    private static Zugangsverweis FeldVerweis(Zugang zugang, string? text)
    {
        var standard = Zugangstabelle.Eintrag(zugang).Standard;
        return Zugangsverweis.Lesen(text, standard) ?? Zugangsverweis.Standard(standard);
    }

    private void AnmeldungAktualisieren()
    {
        OnPropertyChanged(nameof(AnmeldungText));
        OnPropertyChanged(nameof(IstAngemeldet));
        OnPropertyChanged(nameof(IstAbgemeldet));
        AbmeldenCommand.NotifyCanExecuteChanged();
        AnmeldenCommand.NotifyCanExecuteChanged();
    }

    private void BeiZugangGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(AnmeldungAktualisieren);
}
