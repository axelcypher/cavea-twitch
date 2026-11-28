using System.ComponentModel;
using Cavea.App.Anmeldung;
using Cavea.App.Chat;
using Cavea.App.Fluestern;
using Cavea.App.Infrastruktur;
using Cavea.App.Kanaele;
using Cavea.App.Streams;
using Cavea.App.Tracking;
using Cavea.App.Updates;
using Cavea.App.Yamtrack;
using Cavea.App.Web;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Cavea.Wiedergabe.Stream;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Hauptfenster;

/// <summary>
/// Hauptfenster: verbindet Seitenleiste, Stream-Bereich, Chat-Bereich, Tracking und Statusleiste. Der Chat folgt
/// dem Stream im Vordergrund; der Stream folgt nie dem Chat.
/// </summary>
/// <remarks>
/// Nur auf dem UI-Thread verwenden. Freigabe nach docs/architektur.md: <see cref="BeendenAsync"/> läuft beim
/// Herunterfahren auf dem UI-Thread und gibt frei, was dort hängt (Schattenplayer, Streams mit ihren mpv-Fenstern).
/// Alle anderen Teile sind Singletons des Containers; er gibt sie danach selbst frei, auch dieses ViewModel.
/// </remarks>
public sealed partial class HauptViewModel : ObservableObject, IAsyncDisposable
{
    /// <summary>Höchstdauer je Schritt beim Beenden, damit ein hängender Dienst das Schließen nicht blockiert.</summary>
    public static readonly TimeSpan BeendenZeitlimit = TimeSpan.FromSeconds(5);

    /// <summary>So lange nach der letzten Bewegung oder Größenänderung wird die Fensterlage gespeichert.</summary>
    public static readonly TimeSpan FensterlageVerzoegerung = TimeSpan.FromSeconds(2);

    private readonly IStreamWiedergabeFabrik _fabrik;
    private readonly ITwitchAnmeldung _anmeldung;
    private readonly AutostartKoordinator _autostart;
    private readonly IApiAnmeldung _apiAnmeldung;
    private readonly IDialogDienst _dialoge;
    private readonly IEinstellungen _einstellungen;
    private readonly IUiThread _ui;
    private readonly TimeProvider _zeit;
    private readonly ILogger<HauptViewModel> _logger;
    private readonly Lock _fensterlageSperre = new();
    private ITimer? _fensterlageTakt;
    private Fensterlage? _offeneFensterlage;
    private bool _gestartet;
    private bool _beendet;
    private int _entsorgt;

    /// <summary>Verbindet die Bereiche und Dienste des Hauptfensters.</summary>
    public HauptViewModel(
        StreamBereichViewModel streams,
        ChatBereichViewModel chat,
        SeitenleisteViewModel seitenleiste,
        TrackingKoordinator tracking,
        YamtrackKoordinator yamtrack,
        AutostartKoordinator autostart,
        FluesternViewModel fluestern,
        WebAnmeldungsStatus web,
        UpdateHinweisViewModel updates,
        IApiAnmeldung apiAnmeldung,
        ITwitchAnmeldung anmeldung,
        IStreamWiedergabeFabrik fabrik,
        IDialogDienst dialoge,
        IEinstellungen einstellungen,
        IUiThread ui,
        TimeProvider zeit,
        ILogger<HauptViewModel> logger)
    {
        Streams = streams;
        Chat = chat;
        Seitenleiste = seitenleiste;
        Tracking = tracking;
        Yamtrack = yamtrack;
        _autostart = autostart;
        Fluestern = fluestern;
        Web = web;
        Updates = updates;
        _apiAnmeldung = apiAnmeldung;
        _anmeldung = anmeldung;
        _fabrik = fabrik;
        _dialoge = dialoge;
        _einstellungen = einstellungen;
        _ui = ui;
        _zeit = zeit;
        _logger = logger;
    }

    /// <summary>ViewModel des Stream-Bereichs.</summary>
    public StreamBereichViewModel Streams { get; }

    /// <summary>ViewModel des Chat-Bereichs.</summary>
    public ChatBereichViewModel Chat { get; }

    /// <summary>ViewModel der Kanalliste in der Seitenleiste.</summary>
    public SeitenleisteViewModel Seitenleiste { get; }

    /// <summary>Koordinator für Tracking-Plätze und Schattenplayer.</summary>
    public TrackingKoordinator Tracking { get; }

    /// <summary>Meldet die gesehenen Minuten je Stream an Yamtrack und liefert dessen Status.</summary>
    public YamtrackKoordinator Yamtrack { get; }

    /// <summary>ViewModel für Flüstergespräche.</summary>
    public FluesternViewModel Fluestern { get; }

    /// <summary>Status der Twitch-Web-Anmeldung.</summary>
    public WebAnmeldungsStatus Web { get; }

    /// <summary>Hinweis auf eine neue Version (Leiste und Eintrag in der Statusleiste).</summary>
    public UpdateHinweisViewModel Updates { get; }

    /// <summary>Erklärung, warum Streams nicht abspielbar sind (libmpv oder Streamlink fehlt), sonst null.</summary>
    [ObservableProperty]
    public partial string? WiedergabeProblem { get; private set; }

    /// <summary>Gibt an, ob eine Twitch-API-Anmeldung vorliegt.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApiAnmeldenCommand))]
    public partial bool IstApiAngemeldet { get; private set; }

    /// <summary>Anzeigetext zum Anmeldestatus.</summary>
    [ObservableProperty]
    public partial string AnmeldungText { get; private set; } = "Nicht angemeldet";

    /// <summary>Fenstertitel; ungelesene Whispers stehen mit darin.</summary>
    public string Fenstertitel => Fluestern.HatUngelesene ? $"Cavea – {Fluestern.UngelesenText}" : "Cavea";

    /// <summary>Gespeicherte Fensterlage zum Wiederherstellen.</summary>
    public Fensterlage? GespeicherteFensterlage => _einstellungen.Aktuell.Fenster;

    /// <summary>Startet alle Teile und verbindet ihre Ereignisse.</summary>
    public void Starten()
    {
        if (_gestartet)
            return;
        _gestartet = true;

        Streams.Starten();
        Chat.Starten();
        Seitenleiste.Starten();
        Fluestern.Starten();
        Tracking.Starten();
        Yamtrack.Starten();
        _autostart.Starten();
        Updates.Starten();

        Streams.VordergrundGeaendert += BeiVordergrundGeaendert;
        Streams.StreamGeschlossen += BeiStreamGeschlossen;
        Streams.KanalpunkteAngefordert += BeiKanalpunkteAngefordert;
        Fluestern.PropertyChanged += BeiFluesternGeaendert;
        _anmeldung.ZugangGeaendert += BeiZugangGeaendert;
        _einstellungen.Geaendert += BeiEinstellungenGeaendert;

        AnmeldungUebernehmen();
        WiedergabePruefen();
    }

    /// <summary>
    /// Merkt sich die Fensterlage nach Bewegen oder Größenändern und speichert sie, sobald das Fenster
    /// <see cref="FensterlageVerzoegerung"/> lang ruht. So ist sie auch gesichert, wenn Windows die App beim Abmelden beendet.
    /// </summary>
    public void FensterlageGeaendert(Fensterlage lage)
    {
        ArgumentNullException.ThrowIfNull(lage);
        lock (_fensterlageSperre)
        {
            if (_beendet || Volatile.Read(ref _entsorgt) != 0)
                return;
            _offeneFensterlage = lage;
            _fensterlageTakt ??= _zeit.CreateTimer(_ => _ui.Ausfuehren(OffeneFensterlageSpeichern), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _fensterlageTakt.Change(FensterlageVerzoegerung, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Beim Herunterfahren auf dem UI-Thread: speichert die Fensterlage, löst alle Ereignisse und gibt frei, was am
    /// UI-Thread hängt (Schattenplayer, Streams). Den Rest gibt danach der Container frei.
    /// </summary>
    public async Task BeendenAsync(Fensterlage? fensterlage)
    {
        if (_beendet)
            return;
        _beendet = true;

        FensterlageTaktBeenden();
        if (fensterlage is not null)
            await MitZeitlimitAsync(_einstellungen.AendernAsync(e => e with { Fenster = fensterlage }, CancellationToken.None), "Fensterlage speichern");

        Abmelden();

        // Letzte Yamtrack-Berichte vor dem Schließen der Streams; was nicht rausgeht, bleibt für den nächsten Start gespeichert.
        await MitZeitlimitAsync(Yamtrack.BeendenAsync(), "Yamtrack-Berichte senden");

        // Schattenplayer (WebView2) zuerst, dann die Streams samt mpv-Fenstern; beides braucht den UI-Thread.
        await MitZeitlimitAsync(Tracking.SchattenplayerFreigebenAsync(), "Schattenplayer freigeben");
        await MitZeitlimitAsync(Streams.DisposeAsync().AsTask(), "Streams beenden");
    }

    /// <inheritdoc />
    /// <remarks>
    /// Vom Container beim Beenden aufgerufen, womöglich auf einem Pool-Thread: löst nur Ereignisse und den Takt,
    /// rührt nichts an, was am UI-Thread hängt. Idempotent.
    /// </remarks>
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _entsorgt, 1) != 0)
            return ValueTask.CompletedTask;

        FensterlageTaktBeenden();
        Abmelden();
        Yamtrack.Dispose();
        return ValueTask.CompletedTask;
    }

    [RelayCommand]
    private void EinstellungenOeffnen() => _dialoge.EinstellungenZeigen();

    [RelayCommand]
    private void KanallisteVerwalten() => _dialoge.KanallisteVerwaltenZeigen();

    [RelayCommand]
    private void FluesternOeffnen() => _dialoge.FluesternZeigen(null, null);

    [RelayCommand]
    private void WiedergabePruefen() =>
        WiedergabeProblem = _fabrik.IstBereit(out var problem) ? null : problem ?? "Die Wiedergabe ist nicht bereit.";

    [RelayCommand(CanExecute = nameof(KannApiAnmelden))]
    private async Task ApiAnmeldenAsync() => await _apiAnmeldung.AnmeldenAsync();

    private bool KannApiAnmelden() => !IstApiAngemeldet;

    private async Task KanalpunkteOeffnenAsync(Kanal kanal)
    {
        if (await Web.SicherstellenAsync())
        {
            _dialoge.KanalpunkteZeigen(kanal);
            return;
        }

        if (Web.Fehler is not null)
            _dialoge.Fehler("Kanalpunkte", Web.Fehler);
    }

    private void Abmelden()
    {
        if (!_gestartet)
            return;
        _gestartet = false;
        Streams.VordergrundGeaendert -= BeiVordergrundGeaendert;
        Streams.StreamGeschlossen -= BeiStreamGeschlossen;
        Streams.KanalpunkteAngefordert -= BeiKanalpunkteAngefordert;
        Fluestern.PropertyChanged -= BeiFluesternGeaendert;
        _anmeldung.ZugangGeaendert -= BeiZugangGeaendert;
        _einstellungen.Geaendert -= BeiEinstellungenGeaendert;

        // Vor dem Schließen der Streams: Kein Kanal, der gerade live geht, öffnet noch einen neuen.
        _autostart.Dispose();
    }

    private void FensterlageTaktBeenden()
    {
        ITimer? takt;
        lock (_fensterlageSperre)
        {
            takt = _fensterlageTakt;
            _fensterlageTakt = null;
            _offeneFensterlage = null;
        }

        takt?.Dispose();
    }

    private void OffeneFensterlageSpeichern()
    {
        Fensterlage? lage;
        lock (_fensterlageSperre)
        {
            lage = _offeneFensterlage;
            _offeneFensterlage = null;
        }

        if (lage is not null && !_beendet)
            FensterlageSpeichernAsync(lage).OhneWarten(_logger, "Fensterlage speichern");
    }

    private async Task FensterlageSpeichernAsync(Fensterlage lage)
    {
        try
        {
            await _einstellungen.AendernAsync(e => e with { Fenster = lage }, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Beim nächsten Bewegen oder spätestens beim Beenden wird erneut gespeichert.
            _logger.LogWarning(ex, "Fensterlage ließ sich nicht speichern.");
        }
    }

    private async Task MitZeitlimitAsync(Task aufgabe, string vorgang)
    {
        try
        {
            await aufgabe.WaitAsync(BeendenZeitlimit);
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("{Vorgang} dauerte zu lange und wurde übersprungen.", vorgang);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "{Vorgang} ist fehlgeschlagen.", vorgang);
        }
    }

    private void AnmeldungUebernehmen()
    {
        IstApiAngemeldet = _anmeldung.Zustand == AnmeldeZustand.Angemeldet;
        AnmeldungText = _anmeldung.Zustand switch
        {
            AnmeldeZustand.Angemeldet => $"Angemeldet als {_anmeldung.Zugang?.Anzeigename ?? _anmeldung.Zugang?.Login}",
            AnmeldeZustand.Abgelaufen => "Anmeldung abgelaufen",
            _ => "Nicht bei Twitch angemeldet",
        };
    }

    private void BeiVordergrundGeaendert(object? sender, EventArgs e) => Chat.Folgen(Streams.VordergrundStream?.Kanal);

    private void BeiStreamGeschlossen(object? sender, Kanal kanal) => Chat.StreamGeschlossen(kanal.Id);

    private void BeiKanalpunkteAngefordert(object? sender, Kanal kanal) =>
        KanalpunkteOeffnenAsync(kanal).OhneWarten(_logger, "Kanalpunkte öffnen");

    private void BeiFluesternGeaendert(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FluesternViewModel.Ungelesen))
            OnPropertyChanged(nameof(Fenstertitel));
    }

    private void BeiZugangGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(AnmeldungUebernehmen);

    private void BeiEinstellungenGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(() =>
    {
        if (_gestartet)
            WiedergabePruefen();
    });
}
