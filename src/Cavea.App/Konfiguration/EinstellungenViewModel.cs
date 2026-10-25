using System.ComponentModel;
using System.Net.Http;
using Cavea.App.Anmeldung;
using Cavea.App.Infrastruktur;
using Cavea.App.Web;
using Cavea.Core.Einstellungen;
using Cavea.Core.Twitch;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LautstaerkeBereich = Cavea.Core.Einstellungen.Lautstaerke;

namespace Cavea.App.Konfiguration;

/// <summary>Auswahl der Andockseite mit deutscher Beschriftung.</summary>
public sealed record AndockseiteOption(Andockseite Wert, string Name);

/// <summary>Auswahl des Multiview-Layouts mit deutscher Beschriftung.</summary>
public sealed record LayoutOption(MultiviewLayout Wert, string Name);

/// <summary>
/// Einstellungsfenster: Twitch (Client-ID, API- und Web-Anmeldung), Wiedergabe, Chat und Tracking.
/// Gespeichert wird ausschließlich über <see cref="IEinstellungen.AendernAsync"/>.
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
    private readonly IDialogDienst _dialoge;
    private readonly IUiThread _ui;
    private readonly ILogger<EinstellungenViewModel> _logger;
    private readonly string? _bisherigeClientId;

    /// <summary>Initialisiert die bearbeitbaren Anwendungseinstellungen.</summary>
    public EinstellungenViewModel(
        IEinstellungen einstellungen,
        ITwitchAnmeldung anmeldung,
        IApiAnmeldung apiAnmeldung,
        WebAnmeldungsStatus webAnmeldung,
        IDialogDienst dialoge,
        IUiThread ui,
        ILogger<EinstellungenViewModel> logger)
    {
        _einstellungen = einstellungen;
        _anmeldung = anmeldung;
        _apiAnmeldung = apiAnmeldung;
        _dialoge = dialoge;
        _ui = ui;
        _logger = logger;
        WebAnmeldung = webAnmeldung;

        var e = einstellungen.Aktuell;
        _bisherigeClientId = e.TwitchClientId;
        ClientId = e.TwitchClientId ?? string.Empty;
        StreamlinkPfad = e.StreamlinkPfad;
        Qualitaet = e.Qualitaet;
        NiedrigeLatenz = e.NiedrigeLatenz;
        Lautstaerke = LautstaerkeBereich.Begrenzen(e.Lautstaerke);
        StandardLayout = Layouts.FirstOrDefault(o => o.Wert == e.StandardLayout) ?? Layouts[0];
        ChatAndockseite = Andockseiten.FirstOrDefault(o => o.Wert == e.ChatAndockseite) ?? Andockseiten[1];
        ZeitstempelAnzeigen = e.ZeitstempelAnzeigen;
        Hervorhebungen = string.Join(Environment.NewLine, e.Hervorhebungen);
        ChatPuffer = e.ChatPuffer.ToString(Anzeige.Kultur);
        TrackingAktiv = e.TrackingAktiv;
        VordergrundPlatzAktiv = e.VordergrundPlatzAktiv;

        _anmeldung.ZugangGeaendert += BeiZugangGeaendert;
        Validieren();
    }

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
    public void Dispose() => _anmeldung.ZugangGeaendert -= BeiZugangGeaendert;

    /// <inheritdoc />
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(ClientId) or nameof(ChatPuffer) or nameof(StreamlinkPfad) or nameof(Qualitaet))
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
        SpeicherFehler = null;
        try
        {
            await _einstellungen.AendernAsync(
                e => e with
                {
                    TwitchClientId = clientId,
                    StreamlinkPfad = StreamlinkPfad.Trim(),
                    Qualitaet = Qualitaet.Trim(),
                    NiedrigeLatenz = NiedrigeLatenz,
                    Lautstaerke = LautstaerkeBereich.Begrenzen(Lautstaerke),
                    StandardLayout = StandardLayout.Wert,
                    ChatAndockseite = ChatAndockseite.Wert,
                    ZeitstempelAnzeigen = ZeitstempelAnzeigen,
                    Hervorhebungen = woerter,
                    ChatPuffer = puffer,
                    TrackingAktiv = TrackingAktiv,
                    VordergrundPlatzAktiv = VordergrundPlatzAktiv,
                },
                CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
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
    private void StreamlinkSuchen()
    {
        var pfad = _dialoge.DateiWaehlen("streamlink.exe auswählen", "Streamlink (streamlink.exe)|streamlink.exe|Programme (*.exe)|*.exe", StreamlinkPfad);
        if (pfad is not null)
            StreamlinkPfad = pfad;
    }

    private void Validieren()
    {
        Fehler = EinrichtungViewModel.ClientIdPruefen(ClientId)
            ?? (string.IsNullOrWhiteSpace(StreamlinkPfad) ? "Bitte den Streamlink-Pfad angeben (oder „streamlink“ für die Suche im PATH)." : null)
            ?? (string.IsNullOrWhiteSpace(Qualitaet) ? "Bitte eine Standardqualität angeben, z. B. „best“." : null)
            ?? (int.TryParse(ChatPuffer?.Trim(), System.Globalization.NumberStyles.Integer, Anzeige.Kultur, out var puffer) && puffer is >= MinPuffer and <= MaxPuffer
                ? null
                : $"Der Chat-Puffer muss eine Zahl zwischen {MinPuffer} und {MaxPuffer} sein.");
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
