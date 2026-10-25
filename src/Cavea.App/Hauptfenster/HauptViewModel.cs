using System.ComponentModel;
using Cavea.App.Anmeldung;
using Cavea.App.Chat;
using Cavea.App.Fluestern;
using Cavea.App.Infrastruktur;
using Cavea.App.Kanaele;
using Cavea.App.Streams;
using Cavea.App.Tracking;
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
/// <remarks>Nur auf dem UI-Thread verwenden.</remarks>
public sealed partial class HauptViewModel : ObservableObject, IAsyncDisposable
{
    /// <summary>Höchstdauer je Schritt beim Beenden, damit ein hängender Dienst das Schließen nicht blockiert.</summary>
    public static readonly TimeSpan BeendenZeitlimit = TimeSpan.FromSeconds(5);

    private readonly IStreamWiedergabeFabrik _fabrik;
    private readonly ITwitchAnmeldung _anmeldung;
    private readonly AnmeldungsKoordinator _anmeldungsKoordinator;
    private readonly IDialogDienst _dialoge;
    private readonly IEinstellungen _einstellungen;
    private readonly IUiThread _ui;
    private readonly ILogger<HauptViewModel> _logger;
    private bool _gestartet;
    private bool _beendet;
    private bool _entsorgt;

    /// <summary>Verbindet die Bereiche und Dienste des Hauptfensters.</summary>
    public HauptViewModel(
        StreamBereichViewModel streams,
        ChatBereichViewModel chat,
        SeitenleisteViewModel seitenleiste,
        TrackingKoordinator tracking,
        FluesternViewModel fluestern,
        WebAnmeldungsStatus web,
        AnmeldungsKoordinator anmeldungsKoordinator,
        ITwitchAnmeldung anmeldung,
        IStreamWiedergabeFabrik fabrik,
        IDialogDienst dialoge,
        IEinstellungen einstellungen,
        IUiThread ui,
        ILogger<HauptViewModel> logger)
    {
        Streams = streams;
        Chat = chat;
        Seitenleiste = seitenleiste;
        Tracking = tracking;
        Fluestern = fluestern;
        Web = web;
        _anmeldungsKoordinator = anmeldungsKoordinator;
        _anmeldung = anmeldung;
        _fabrik = fabrik;
        _dialoge = dialoge;
        _einstellungen = einstellungen;
        _ui = ui;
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

    /// <summary>ViewModel für Flüstergespräche.</summary>
    public FluesternViewModel Fluestern { get; }

    /// <summary>Status der Twitch-Web-Anmeldung.</summary>
    public WebAnmeldungsStatus Web { get; }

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

        Streams.VordergrundGeaendert += BeiVordergrundGeaendert;
        Streams.StreamGeschlossen += BeiStreamGeschlossen;
        Streams.KanalpunkteAngefordert += BeiKanalpunkteAngefordert;
        Fluestern.PropertyChanged += BeiFluesternGeaendert;
        _anmeldung.ZugangGeaendert += BeiZugangGeaendert;
        _einstellungen.Geaendert += BeiEinstellungenGeaendert;

        AnmeldungUebernehmen();
        WiedergabePruefen();
    }

    /// <summary>Speichert die Fensterlage und gibt Streams, Schattenplayer und Abos frei.</summary>
    public async Task BeendenAsync(Fensterlage? fensterlage)
    {
        if (_beendet)
            return;
        _beendet = true;

        if (fensterlage is not null)
            await MitZeitlimitAsync(_einstellungen.AendernAsync(e => e with { Fenster = fensterlage }, CancellationToken.None), "Fensterlage speichern");

        await DisposeAsync();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        // Der Container gibt Singletons beim Beenden erneut frei, dann womöglich nicht mehr auf dem UI-Thread.
        if (_entsorgt)
            return;
        _entsorgt = true;

        if (_gestartet)
        {
            _gestartet = false;
            Streams.VordergrundGeaendert -= BeiVordergrundGeaendert;
            Streams.StreamGeschlossen -= BeiStreamGeschlossen;
            Streams.KanalpunkteAngefordert -= BeiKanalpunkteAngefordert;
            Fluestern.PropertyChanged -= BeiFluesternGeaendert;
            _anmeldung.ZugangGeaendert -= BeiZugangGeaendert;
            _einstellungen.Geaendert -= BeiEinstellungenGeaendert;
        }

        // Schattenplayer (WebView2) auf dem UI-Thread vor allem anderen freigeben.
        await MitZeitlimitAsync(Tracking.SchattenplayerFreigebenAsync(), "Schattenplayer freigeben");
        await MitZeitlimitAsync(Streams.DisposeAsync().AsTask(), "Streams beenden");
        Chat.Dispose();
        Seitenleiste.Dispose();
        Fluestern.Dispose();
        _anmeldungsKoordinator.Dispose();
    }

    [RelayCommand]
    private void KanalOeffnen()
    {
        var kanal = _dialoge.KanalAbfragen("Kanal öffnen", "Kanalname oder Twitch-Adresse:");
        if (kanal is not null)
            Streams.Oeffnen(kanal);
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
    private Task ApiAnmeldenAsync() => _anmeldungsKoordinator.AnmeldenAsync();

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
