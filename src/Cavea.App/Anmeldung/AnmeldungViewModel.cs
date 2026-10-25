using System.Net.Http;
using Cavea.App.Infrastruktur;
using Cavea.Core.Twitch;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Anmeldung;

/// <summary>Abschnitt des Anmeldedialogs.</summary>
public enum AnmeldePhase
{
    /// <summary>Code wird bei Twitch angefordert.</summary>
    Startet,

    /// <summary>Code ist da; der Nutzer gibt ihn im Browser frei.</summary>
    WartetAufFreigabe,

    Fehlgeschlagen,

    Erfolgreich,
}

/// <summary>Anmeldedialog mit Device-Code: Code groß anzeigen, im Browser freigeben, warten mit Abbrechen.</summary>
public sealed partial class AnmeldungViewModel : DialogViewModel, IDisposable
{
    private readonly ITwitchAnmeldung _anmeldung;
    private readonly IBrowserStarter _browser;
    private readonly IZwischenablage _zwischenablage;
    private readonly ILogger<AnmeldungViewModel> _logger;
    private CancellationTokenSource? _abbruch;
    private bool _entsorgt;

    /// <summary>Initialisiert die Anmeldung mit den benötigten Diensten.</summary>
    public AnmeldungViewModel(ITwitchAnmeldung anmeldung, IBrowserStarter browser, IZwischenablage zwischenablage, ILogger<AnmeldungViewModel> logger)
    {
        _anmeldung = anmeldung;
        _browser = browser;
        _zwischenablage = zwischenablage;
        _logger = logger;
    }

    /// <summary>Aktuelle Phase der Anmeldung.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Wartet), nameof(IstFehlgeschlagen), nameof(Statustext))]
    [NotifyCanExecuteChangedFor(nameof(BrowserOeffnenCommand), nameof(CodeKopierenCommand), nameof(ErneutVersuchenCommand))]
    public partial AnmeldePhase Phase { get; private set; }

    /// <summary>Code zur Freigabe der Anmeldung im Browser.</summary>
    [ObservableProperty]
    public partial string? NutzerCode { get; private set; }

    /// <summary>Adresse zur Freigabe der Anmeldung.</summary>
    [ObservableProperty]
    public partial Uri? PruefAdresse { get; private set; }

    /// <summary>Angezeigter Ablaufzeitpunkt des Anmeldecodes.</summary>
    [ObservableProperty]
    public partial string? GueltigBis { get; private set; }

    /// <summary>Aktuelle Fehlermeldung für die Anzeige.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Statustext))]
    public partial string? Fehler { get; private set; }

    /// <summary>Aktueller Hinweis für die Anzeige.</summary>
    [ObservableProperty]
    public partial string? Hinweis { get; private set; }

    /// <summary>Gibt an, ob die Anmeldung noch auf Freigabe wartet.</summary>
    public bool Wartet => Phase is AnmeldePhase.Startet or AnmeldePhase.WartetAufFreigabe;

    /// <summary>Gibt an, ob die Anmeldung fehlgeschlagen ist.</summary>
    public bool IstFehlgeschlagen => Phase == AnmeldePhase.Fehlgeschlagen;

    /// <summary>Anzeigetext zur aktuellen Anmeldephase.</summary>
    public string Statustext => Phase switch
    {
        AnmeldePhase.Startet => "Code wird bei Twitch angefordert …",
        AnmeldePhase.WartetAufFreigabe => "Warte auf deine Freigabe im Browser …",
        AnmeldePhase.Erfolgreich => "Angemeldet.",
        _ => Fehler ?? "Die Anmeldung ist fehlgeschlagen.",
    };

    /// <summary>Fordert einen Code an und wartet auf die Freigabe; schließt den Dialog bei Erfolg.</summary>
    public async Task StartenAsync()
    {
        if (_entsorgt)
            return;

        _abbruch?.Cancel();
        _abbruch?.Dispose();
        _abbruch = new CancellationTokenSource();
        var ct = _abbruch.Token;

        Phase = AnmeldePhase.Startet;
        Fehler = null;
        Hinweis = null;
        NutzerCode = null;
        PruefAdresse = null;
        GueltigBis = null;
        try
        {
            var geraet = await _anmeldung.AnmeldungBeginnenAsync(ct);
            NutzerCode = geraet.NutzerCode;
            PruefAdresse = geraet.PruefAdresse;
            GueltigBis = $"Der Code ist bis {geraet.GueltigBis.ToLocalTime().ToString("HH:mm", Anzeige.Kultur)} Uhr gültig.";
            Phase = AnmeldePhase.WartetAufFreigabe;

            await _anmeldung.AnmeldungAbschliessenAsync(geraet, ct);
            Phase = AnmeldePhase.Erfolgreich;
            Schliessen(true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is TwitchFehler or HttpRequestException)
        {
            _logger.LogWarning(ex, "Anmeldung bei Twitch fehlgeschlagen.");
            Fehler = ex is TwitchFehler
                ? ex.Message
                : "Twitch ist gerade nicht erreichbar. Prüfe die Internetverbindung und versuche es erneut.";
            Phase = AnmeldePhase.Fehlgeschlagen;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _entsorgt = true;
        _abbruch?.Cancel();
        _abbruch?.Dispose();
        _abbruch = null;
    }

    [RelayCommand(CanExecute = nameof(HatCode))]
    private void BrowserOeffnen()
    {
        if (PruefAdresse is not null && !_browser.Oeffnen(PruefAdresse))
            Hinweis = $"Der Browser ließ sich nicht öffnen. Rufe {PruefAdresse} selbst auf.";
    }

    [RelayCommand(CanExecute = nameof(HatCode))]
    private void CodeKopieren()
    {
        if (NutzerCode is null)
            return;
        Hinweis = _zwischenablage.TextSetzen(NutzerCode)
            ? "Code kopiert."
            : "Die Zwischenablage ist gerade belegt; bitte den Code abtippen.";
    }

    private bool HatCode() => Phase == AnmeldePhase.WartetAufFreigabe && NutzerCode is not null;

    [RelayCommand(CanExecute = nameof(IstFehlgeschlagen))]
    private Task ErneutVersuchenAsync() => StartenAsync();

    [RelayCommand]
    private void Abbrechen()
    {
        _abbruch?.Cancel();
        Schliessen(false);
    }
}
