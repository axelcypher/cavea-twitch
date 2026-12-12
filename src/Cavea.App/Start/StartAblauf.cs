using System.Net.Http;
using System.Windows;
using Cavea.App.Anmeldung;
using Cavea.App.Bilder;
using Cavea.App.Hauptfenster;
using Cavea.App.Infrastruktur;
using Cavea.App.Web;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Cavea.Core.Yamtrack;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Start;

/// <summary>
/// Startablauf: Einstellungen und Kanalliste laden, App-Liste der Zugangsdaten schreiben, fehlende Client-ID einrichten, Anmeldung wiederherstellen
/// oder neu anmelden, dann Hauptfenster zeigen und Chat, Flüstern und Live-Status starten.
/// </summary>
/// <remarks>Auf dem UI-Thread ausführen.</remarks>
public sealed class StartAblauf
{
    private readonly IServiceProvider _dienste;
    private readonly IEinstellungen _einstellungen;
    private readonly IKanalliste _kanalliste;
    private readonly ITwitchAnmeldung _anmeldung;
    private readonly IDialogDienst _dialoge;
    private readonly ILogger<StartAblauf> _logger;

    /// <summary>Verbindet die Dienste für den Anwendungsstart.</summary>
    public StartAblauf(
        IServiceProvider dienste,
        IEinstellungen einstellungen,
        IKanalliste kanalliste,
        ITwitchAnmeldung anmeldung,
        IDialogDienst dialoge,
        ILogger<StartAblauf> logger)
    {
        _dienste = dienste;
        _einstellungen = einstellungen;
        _kanalliste = kanalliste;
        _anmeldung = anmeldung;
        _dialoge = dialoge;
        _logger = logger;
    }

    /// <summary>Das Hauptfenster, sobald es gezeigt wurde.</summary>
    public HauptFenster? Hauptfenster { get; private set; }

    /// <summary>Das ViewModel des Hauptfensters, sobald es gestartet wurde.</summary>
    public HauptViewModel? Haupt { get; private set; }

    /// <param name="vorDemAnzeigen">Wird mit dem Hauptfenster aufgerufen, bevor es erscheint (z. B. um das Schließen abzufangen).</param>
    /// <param name="ct">Abbruch des Starts.</param>
    /// <returns>false, wenn der Nutzer die Einrichtung abgebrochen hat; die App beendet sich dann.</returns>
    /// <remarks>
    /// Eine abgebrochene Anmeldung beendet die App nicht: Das Hauptfenster startet dann abgemeldet. Die Wiedergabe
    /// funktioniert, Chat und Live-Status zeigen einen „Anmelden“-Hinweis. So startet Cavea auch ohne Netz.
    /// </remarks>
    public async Task<bool> AusfuehrenAsync(Action<HauptFenster> vorDemAnzeigen, CancellationToken ct)
    {
        await Task.WhenAll(_einstellungen.LadenAsync(ct), _kanalliste.LadenAsync(ct));
        // Vor dem ersten Fenster: Glas gilt für alle Fenster dieses Laufs (Änderungen wirken beim nächsten Start).
        Gemeinsam.Glas.Gewuenscht = _einstellungen.Aktuell.DurchscheinenderHintergrund;
        // App-Liste für Castellan: welche Einträge im Windows-Tresor Cavea liest; folgt danach jeder Änderung.
        _dienste.GetRequiredService<AppListenDienst>().StartenAsync().OhneWarten(_logger, "App-Liste der Zugangsdaten schreiben");

        if (string.IsNullOrWhiteSpace(_einstellungen.Aktuell.TwitchClientId) && !_dialoge.EinrichtungZeigen())
        {
            _logger.LogInformation("Einrichtung abgebrochen; Cavea wird beendet.");
            return false;
        }

        if (!await AnmeldungWiederherstellenAsync(ct) && !_dialoge.AnmeldungZeigen())
            _logger.LogInformation("Anmeldung übersprungen; Cavea startet abgemeldet (Wiedergabe ja, Chat und Live-Status nein).");

        Haupt = _dienste.GetRequiredService<HauptViewModel>();
        Hauptfenster = _dienste.GetRequiredService<HauptFenster>();
        vorDemAnzeigen(Hauptfenster);
        Haupt.Starten();
        Application.Current.MainWindow = Hauptfenster;
        Hauptfenster.Show();

        var anmeldungsKoordinator = _dienste.GetRequiredService<AnmeldungsKoordinator>();
        anmeldungsKoordinator.Ueberwachen();
        _dienste.GetRequiredService<ILiveStatusDienst>().Starten();
        _dienste.GetRequiredService<IYamtrackScrobbler>().StartenAsync(ct).OhneWarten(_logger, "Yamtrack starten");
        anmeldungsKoordinator.VerbindenAsync().OhneWarten(_logger, "Chat und Flüstern verbinden");
        _dienste.GetRequiredService<BildCache>().AufraeumenAsync().OhneWarten(_logger, "Bild-Cache aufräumen");
        await _dienste.GetRequiredService<WebAnmeldungsStatus>().PruefenAsync();

        _logger.LogInformation("Start abgeschlossen.");
        return true;
    }

    private async Task<bool> AnmeldungWiederherstellenAsync(CancellationToken ct)
    {
        try
        {
            return await _anmeldung.WiederherstellenAsync(ct);
        }
        catch (Exception ex) when (ex is TwitchFehler or HttpRequestException)
        {
            _logger.LogWarning(ex, "Gespeicherte Anmeldung ließ sich nicht wiederherstellen.");
            return false;
        }
    }
}
