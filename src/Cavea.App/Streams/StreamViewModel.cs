using Cavea.App.Infrastruktur;
using Cavea.Core.Kanaele;
using Cavea.Wiedergabe.Mpv;
using Cavea.Wiedergabe.Schattenplayer;
using Cavea.Wiedergabe.Stream;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LautstaerkeBereich = Cavea.Core.Einstellungen.Lautstaerke;

namespace Cavea.App.Streams;

/// <summary>Was ein Stream von seinem Stream-Bereich braucht.</summary>
public interface IStreamUmgebung
{
    /// <summary>Klick ins Bild: Kachel auswählen.</summary>
    void Auswaehlen(StreamViewModel stream);

    /// <summary>Doppelklick ins Bild: Kachel zum Fokus machen bzw. Vollbild umschalten.</summary>
    void Doppelklick(StreamViewModel stream);

    /// <summary>Setzt die Kachel als Fokus im Multiview.</summary>
    void ZumFokus(StreamViewModel stream);

    /// <summary>Kachel aus dem Multiview in einen eigenen Stream-Tab lösen.</summary>
    void Loesen(StreamViewModel stream);

    /// <summary>Schließt die Stream-Kachel.</summary>
    void StreamSchliessen(StreamViewModel stream);

    /// <summary>Session-Vorrang (Platz 1) an diesen Stream heften bzw. lösen.</summary>
    void AnheftenUmschalten(StreamViewModel stream);

    /// <summary>Öffnet die Kanalpunkteansicht für den Stream.</summary>
    void KanalpunkteOeffnen(StreamViewModel stream);

    /// <summary>Schaltet die Vollbilddarstellung um.</summary>
    void VollbildUmschalten();

    /// <summary>
    /// Ob der Stream ein Bild zeigt, hat sich geändert (für die Tracking-Lage), oder die Wiedergabe meldet neu
    /// „offline“ (für den Neustart, wenn Twitch den Kanal weiter als live führt).
    /// </summary>
    void WiedergabeGeaendert(StreamViewModel stream);
}

/// <summary>
/// Ein offener Stream: genau eine <see cref="IStreamWiedergabe"/> und genau ein mpv-Steuerelement, das beim Wechsel
/// zwischen Stream-Tab und Kachel umgehängt, nie neu erzeugt wird. Die Wiedergabe startet nur einmal.
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden; Ereignisse der Wiedergabe werden hierher gebracht.</remarks>
public sealed partial class StreamViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IStreamWiedergabe _wiedergabe;
    private readonly IMpvFenster _mpvFenster;
    private readonly IStreamUmgebung _umgebung;
    private readonly IUiThread _ui;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _abbruch = new();
    private bool _gestartet;
    private bool _entsorgt;
    private bool _uebernimmtQualitaet;

    /// <param name="kanal">Kanal des Streams.</param>
    /// <param name="wiedergabe">Wiedergabe aus der Fabrik; gehört ab jetzt diesem ViewModel.</param>
    /// <param name="mpvFenster">Das einzige mpv-Steuerelement dieses Streams; gehört ab jetzt diesem ViewModel.</param>
    /// <param name="umgebung">Stream-Bereich, der Auswahl, Layout und Schließen regelt.</param>
    /// <param name="ui">Wechsel auf den UI-Thread.</param>
    /// <param name="lautstaerke">Anfangslautstärke 0 bis 100.</param>
    /// <param name="logger">Logger.</param>
    public StreamViewModel(Kanal kanal, IStreamWiedergabe wiedergabe, IMpvFenster mpvFenster, IStreamUmgebung umgebung, IUiThread ui, int lautstaerke, ILogger logger)
    {
        Kanal = kanal;
        _wiedergabe = wiedergabe;
        _mpvFenster = mpvFenster;
        _umgebung = umgebung;
        _ui = ui;
        _logger = logger;

        Fenster = mpvFenster;
        Lautstaerke = LautstaerkeBereich.Begrenzen(lautstaerke);
        IstHoerbar = true;
        IstSichtbar = true;

        _wiedergabe.ZustandGeaendert += BeiZustandGeaendert;
        _mpvFenster.Klick += BeiKlick;
        _mpvFenster.Doppelklick += BeiDoppelklick;
        ZustandUebernehmen();
        TonAnwenden();
    }

    /// <summary>Zugeordneter Twitch-Kanal.</summary>
    public Kanal Kanal { get; }

    /// <summary>Titel für die Anzeige.</summary>
    public string Titel => Kanal.Anzeigename;


    /// <summary>Was die Ansicht als Bildfläche einhängt; null nach dem Freigeben.</summary>
    [ObservableProperty]
    public partial object? Fenster { get; private set; }

    /// <summary>Aktueller Zustand für die Anzeige.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZustandText), nameof(ZeigtBild), nameof(IstGestoert))]
    public partial WiedergabeZustand Zustand { get; private set; }

    /// <summary>Aktuelle Fehlermeldung der Stream-Wiedergabe.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZustandText))]
    public partial string? Fehlermeldung { get; private set; }

    /// <summary>Schrittweite von „Lauter“ und „Leiser“ im Menü schmaler Kacheln.</summary>
    public const int LautstaerkeSchritt = 10;

    /// <summary>Lautstärke der Stream-Wiedergabe.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LautstaerkeText))]
    [NotifyCanExecuteChangedFor(nameof(LauterCommand), nameof(LeiserCommand))]
    public partial int Lautstaerke { get; set; }

    /// <summary>Lautstärke für das Menü schmaler Kacheln, in denen der Regler keinen Platz hat.</summary>
    public string LautstaerkeText => $"Lautstärke: {Lautstaerke} %";

    /// <summary>Vom Nutzer stummgeschaltet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IstTonAus), nameof(StummBeschriftung))]
    public partial bool IstStumm { get; set; }

    /// <summary>Ob dieser Stream Ton haben darf: Vordergrund-Tab bzw. ausgewählte Kachel.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IstTonAus), nameof(StummBeschriftung))]
    public partial bool IstHoerbar { get; set; }

    /// <summary>Ob das Bild zu sehen ist (Vordergrund-Tab); sonst dekodiert mpv kein Video.</summary>
    [ObservableProperty]
    public partial bool IstSichtbar { get; set; }

    /// <summary>Ausgewählte Kachel im Multiview.</summary>
    [ObservableProperty]
    public partial bool IstAusgewaehlt { get; set; }

    /// <summary>Gibt an, ob die Kachel den Multiview-Fokus hat.</summary>
    [ObservableProperty]
    public partial bool IstFokus { get; set; }

    /// <summary>Gibt an, ob die Kachel zu einem Multiview gehört.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoesenCommand), nameof(ZumFokusCommand))]
    public partial bool IstImMultiview { get; set; }

    /// <summary>Wählbare Qualitäten; enthält immer die aktuelle.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Qualitaeten { get; private set; } = [];

    /// <summary>Ausgewählte Qualität der Stream-Wiedergabe.</summary>
    [ObservableProperty]
    public partial string? GewaehlteQualitaet { get; set; }

    /// <summary>Aktueller Live-Status des Kanals.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveText))]
    public partial LiveStatus? Live { get; set; }

    /// <summary>Tracking-Platz (1 oder 2), den der Schattenplayer dieses Kanals gerade hat.</summary>
    [ObservableProperty]
    public partial int? TrackingPlatz { get; set; }

    /// <summary>Aktueller Zustand des zugeordneten Schattenplayers.</summary>
    [ObservableProperty]
    public partial SchattenplayerZustand? TrackingZustand { get; set; }

    /// <summary>Kurztext für das Tracking-Abzeichen, z. B. „Platz 1 · zählt (12 min)“.</summary>
    [ObservableProperty]
    public partial string? TrackingText { get; set; }

    /// <summary>Session-Vorrang liegt auf diesem Stream.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AnheftenBeschriftung))]
    public partial bool IstAngeheftet { get; set; }

    /// <summary>Ob mpv ein Bild zeigt; sonst zeigt die Ansicht an seiner Stelle den Zustand.</summary>
    public bool ZeigtBild => Zustand is WiedergabeZustand.Puffert or WiedergabeZustand.Spielt;

    /// <summary>Offline oder Fehler: „Neu laden“ hervorheben.</summary>
    public bool IstGestoert => Zustand is WiedergabeZustand.Offline or WiedergabeZustand.Fehler;

    /// <summary>Gibt an, ob die Kachel keinen Ton ausgibt.</summary>
    public bool IstTonAus => IstStumm || !IstHoerbar;

    /// <summary>Beschriftung der Stummschaltung für die Kachel.</summary>
    public string StummBeschriftung => IstStumm ? "Ton einschalten (M)" : IstHoerbar ? "Stumm schalten (M)" : "Stumm, weil eine andere Kachel ausgewählt ist";

    /// <summary>Beschriftung zum Ändern des Session-Vorrangs.</summary>
    public string AnheftenBeschriftung => IstAngeheftet ? "Platz 1 lösen" : "Platz 1 anheften (Session-Vorrang)";

    /// <summary>Anzeigetext zum aktuellen Zustand.</summary>
    public string ZustandText => Zustand switch
    {
        WiedergabeZustand.Wartet => "Wird vorbereitet …",
        WiedergabeZustand.Startet => "Stream wird gestartet …",
        WiedergabeZustand.Puffert => "Puffert …",
        WiedergabeZustand.Spielt => "Live",
        WiedergabeZustand.Offline => $"{Kanal.Anzeigename} ist gerade offline.",
        WiedergabeZustand.Fehler => Fehlermeldung ?? "Die Wiedergabe ist fehlgeschlagen.",
        WiedergabeZustand.Beendet => "Beendet",
        _ => string.Empty,
    };

    /// <summary>„Titel · Kategorie · 1.234 Zuschauer“, solange der Kanal live ist.</summary>
    public string? LiveText
    {
        get
        {
            if (Live is not { IstLive: true } live)
                return null;
            var teile = new List<string>(3);
            if (!string.IsNullOrWhiteSpace(live.Titel))
                teile.Add(live.Titel.Trim());
            if (!string.IsNullOrWhiteSpace(live.Kategorie))
                teile.Add(live.Kategorie.Trim());
            teile.Add($"{Anzeige.Zahl(live.Zuschauer)} Zuschauer");
            return string.Join(" · ", teile);
        }
    }

    /// <summary>Startet die Wiedergabe im mpv-Steuerelement; nur der erste Aufruf wirkt.</summary>
    public void Starten()
    {
        if (_gestartet || _entsorgt)
            return;
        _gestartet = true;
        StartenAsync().OhneWarten(_logger, $"Wiedergabe von {Kanal.Login} starten");
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_entsorgt)
            return;
        _entsorgt = true;

        _wiedergabe.ZustandGeaendert -= BeiZustandGeaendert;
        _mpvFenster.Klick -= BeiKlick;
        _mpvFenster.Doppelklick -= BeiDoppelklick;
        _abbruch.Cancel();

        // Erst aus der Ansicht lösen, dann die Wiedergabe beenden, zuletzt das Fenster zerstören.
        Fenster = null;
        try
        {
            await _wiedergabe.DisposeAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Wiedergabe von {Kanal} ließ sich nicht sauber beenden.", Kanal.Login);
        }

        if (_mpvFenster is IDisposable fenster)
            _ui.Ausfuehren(fenster.Dispose);

        _abbruch.Dispose();
    }

    /// <summary>Der Kanal ist wieder live, die Wiedergabe stand auf „offline“: einmal neu starten.</summary>
    internal void NeuStartenWeilLive()
    {
        if (_entsorgt)
            return;
        _logger.LogInformation("{Kanal} ist wieder live; die Wiedergabe startet neu.", Kanal.Login);
        NeuLadenAsync().OhneWarten(_logger, $"Wiedergabe von {Kanal.Login} neu starten");
    }

    partial void OnLautstaerkeChanged(int value)
    {
        if (!_entsorgt)
            _wiedergabe.Lautstaerke = LautstaerkeBereich.Begrenzen(value);
    }

    partial void OnIstSichtbarChanged(bool value)
    {
        if (!_entsorgt)
            _wiedergabe.Sichtbar = value;
    }

    partial void OnIstStummChanged(bool value) => TonAnwenden();

    partial void OnIstHoerbarChanged(bool value) => TonAnwenden();

    partial void OnGewaehlteQualitaetChanged(string? value)
    {
        if (_uebernimmtQualitaet || _entsorgt || string.IsNullOrWhiteSpace(value) || value == _wiedergabe.Qualitaet)
            return;
        QualitaetSetzenAsync(value).OhneWarten(_logger, $"Qualität von {Kanal.Login} setzen");
    }

    [RelayCommand]
    private void StummUmschalten() => IstStumm = !IstStumm;

    [RelayCommand(CanExecute = nameof(KannLauter))]
    private void Lauter() => Lautstaerke = LautstaerkeBereich.Begrenzen(Lautstaerke + LautstaerkeSchritt);

    private bool KannLauter() => Lautstaerke < LautstaerkeBereich.Max;

    [RelayCommand(CanExecute = nameof(KannLeiser))]
    private void Leiser() => Lautstaerke = LautstaerkeBereich.Begrenzen(Lautstaerke - LautstaerkeSchritt);

    private bool KannLeiser() => Lautstaerke > LautstaerkeBereich.Min;

    /// <summary>Qualität aus dem Überlaufmenü schmaler Kacheln wählen.</summary>
    [RelayCommand]
    private void QualitaetWaehlen(string? qualitaet)
    {
        if (!string.IsNullOrWhiteSpace(qualitaet))
            GewaehlteQualitaet = qualitaet;
    }

    [RelayCommand]
    private async Task NeuLadenAsync()
    {
        try
        {
            await _wiedergabe.NeuStartenAsync(_abbruch.Token);
        }
        catch (OperationCanceledException) when (_abbruch.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Neustart von {Kanal} fehlgeschlagen.", Kanal.Login);
            Fehlermeldung = Fehlertexte.MitVorgang("Der Stream ließ sich nicht neu laden", ex);
            Zustand = WiedergabeZustand.Fehler;
        }
    }

    [RelayCommand]
    private void Anheften() => _umgebung.AnheftenUmschalten(this);

    [RelayCommand]
    private void Kanalpunkte() => _umgebung.KanalpunkteOeffnen(this);

    [RelayCommand]
    private void Vollbild() => _umgebung.VollbildUmschalten();

    [RelayCommand(CanExecute = nameof(IstImMultiview))]
    private void Loesen() => _umgebung.Loesen(this);

    [RelayCommand(CanExecute = nameof(IstImMultiview))]
    private void ZumFokus() => _umgebung.ZumFokus(this);

    [RelayCommand]
    private void Schliessen() => _umgebung.StreamSchliessen(this);

    [RelayCommand]
    private void Auswaehlen() => _umgebung.Auswaehlen(this);

    [RelayCommand]
    private void Doppelklick() => _umgebung.Doppelklick(this);


    private async Task StartenAsync()
    {
        try
        {
            await _wiedergabe.StartenAsync(_mpvFenster, _abbruch.Token);
        }
        catch (OperationCanceledException) when (_abbruch.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Wiedergabe von {Kanal} ließ sich nicht starten.", Kanal.Login);
            if (_entsorgt)
                return;
            Fehlermeldung = Fehlertexte.MitVorgang("Die Wiedergabe ließ sich nicht starten", ex);
            Zustand = WiedergabeZustand.Fehler;
        }
    }

    private async Task QualitaetSetzenAsync(string qualitaet)
    {
        try
        {
            await _wiedergabe.QualitaetSetzenAsync(qualitaet, _abbruch.Token);
        }
        catch (OperationCanceledException) when (_abbruch.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Qualität {Qualitaet} für {Kanal} ließ sich nicht setzen.", qualitaet, Kanal.Login);
            Fehlermeldung = Fehlertexte.MitVorgang("Die Qualität ließ sich nicht ändern", ex);
            ZustandUebernehmen();
        }
    }

    private void TonAnwenden()
    {
        if (_entsorgt)
            return;
        _wiedergabe.Lautstaerke = Lautstaerke;
        _wiedergabe.Stumm = IstTonAus;
    }

    private void BeiZustandGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(ZustandUebernehmen);

    private void BeiKlick(object? sender, EventArgs e) => _ui.Ausfuehren(() =>
    {
        if (!_entsorgt)
            _umgebung.Auswaehlen(this);
    });

    private void BeiDoppelklick(object? sender, EventArgs e) => _ui.Ausfuehren(() =>
    {
        if (!_entsorgt)
            _umgebung.Doppelklick(this);
    });

    private void ZustandUebernehmen()
    {
        if (_entsorgt)
            return;

        var zeigteBild = ZeigtBild;
        var vorher = Zustand;
        Zustand = _wiedergabe.Zustand;
        Fehlermeldung = _wiedergabe.Fehlermeldung ?? (Zustand == WiedergabeZustand.Fehler ? Fehlermeldung : null);

        var aktuelle = _wiedergabe.Qualitaet;
        var verfuegbar = _wiedergabe.VerfuegbareQualitaeten;
        var liste = string.IsNullOrWhiteSpace(aktuelle) || verfuegbar.Contains(aktuelle)
            ? verfuegbar
            : [aktuelle, .. verfuegbar];
        if (!liste.SequenceEqual(Qualitaeten))
            Qualitaeten = [.. liste];

        _uebernimmtQualitaet = true;
        try
        {
            GewaehlteQualitaet = string.IsNullOrWhiteSpace(aktuelle) ? null : aktuelle;
        }
        finally
        {
            _uebernimmtQualitaet = false;
        }

        if (zeigteBild != ZeigtBild || (Zustand == WiedergabeZustand.Offline && vorher != WiedergabeZustand.Offline))
            _umgebung.WiedergabeGeaendert(this);
    }
}
