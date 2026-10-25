using System.Net.Http;
using Cavea.App.Infrastruktur;
using Cavea.Core.Chat;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Anmeldung;

/// <summary>
/// Hält die API-Anmeldung am Leben: Läuft die Anmeldung ab, öffnet sich der Anmeldedialog; danach verbinden sich
/// Chat und Flüstern erneut. Ohne Anmeldung läuft die App weiter (Wiedergabe ja, Chat und Live-Status nein).
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden; <see cref="ITwitchAnmeldung.ZugangGeaendert"/> wird hierher gebracht.</remarks>
public sealed class AnmeldungsKoordinator : IApiAnmeldung, IDisposable
{
    private readonly ITwitchAnmeldung _anmeldung;
    private readonly IChatDienst _chat;
    private readonly IFluesterDienst _fluestern;
    private readonly IDialogDienst _dialoge;
    private readonly IUiThread _ui;
    private readonly ILogger<AnmeldungsKoordinator> _logger;
    private AnmeldeZustand _letzterZustand;
    private bool _ueberwacht;
    private bool _dialogOffen;
    private volatile bool _beendet;

    /// <summary>Verbindet die Dienste zur Koordination der Anmeldung.</summary>
    public AnmeldungsKoordinator(
        ITwitchAnmeldung anmeldung,
        IChatDienst chat,
        IFluesterDienst fluestern,
        IDialogDienst dialoge,
        IUiThread ui,
        ILogger<AnmeldungsKoordinator> logger)
    {
        _anmeldung = anmeldung;
        _chat = chat;
        _fluestern = fluestern;
        _dialoge = dialoge;
        _ui = ui;
        _logger = logger;
    }

    /// <summary>Reagiert ab jetzt auf Änderungen des Zugangs.</summary>
    public void Ueberwachen()
    {
        if (_ueberwacht || _beendet)
            return;
        _ueberwacht = true;
        _letzterZustand = _anmeldung.Zustand;
        _anmeldung.ZugangGeaendert += BeiZugangGeaendert;
    }

    /// <inheritdoc />
    public async Task<bool> AnmeldenAsync()
    {
        if (_dialogOffen || _beendet)
            return false;

        _dialogOffen = true;
        bool angemeldet;
        try
        {
            angemeldet = _dialoge.AnmeldungZeigen();
        }
        finally
        {
            _dialogOffen = false;
        }

        if (angemeldet)
            await VerbindenAsync();
        return angemeldet;
    }

    /// <summary>Baut Chat- und Flüsterverbindung auf, soweit angemeldet und getrennt; Fehler werden geloggt.</summary>
    public async Task VerbindenAsync()
    {
        if (_anmeldung.Zustand != AnmeldeZustand.Angemeldet)
            return;

        if (_chat.Zustand == VerbindungsZustand.Getrennt)
        {
            try
            {
                await _chat.VerbindenAsync(CancellationToken.None);
            }
            catch (Exception ex) when (ex is TwitchFehler or HttpRequestException or IOException)
            {
                _logger.LogWarning(ex, "Chat ließ sich nicht verbinden.");
            }
        }

        if (_fluestern.Zustand == VerbindungsZustand.Getrennt)
        {
            try
            {
                await _fluestern.StartenAsync(CancellationToken.None);
            }
            catch (Exception ex) when (ex is TwitchFehler or HttpRequestException or IOException)
            {
                _logger.LogWarning(ex, "Flüstern ließ sich nicht starten.");
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // Darf auf einem Pool-Thread laufen: meldet nur ab.
        _beendet = true;
        _anmeldung.ZugangGeaendert -= BeiZugangGeaendert;
    }

    // Eingereiht statt sofort: Der Dialog öffnet sich nicht mitten in einem anderen Vorgang (etwa im Einstellungsdialog).
    private void BeiZugangGeaendert(object? sender, EventArgs e) => _ui.Einreihen(() =>
    {
        var zustand = _anmeldung.Zustand;
        var vorher = _letzterZustand;
        _letzterZustand = zustand;

        // Nur ein Ablauf führt in den Dialog; wer sich selbst abmeldet, bleibt abgemeldet und kann sich über „Anmelden“ neu anmelden.
        if (_beendet || _dialogOffen || zustand != AnmeldeZustand.Abgelaufen || vorher == AnmeldeZustand.Abgelaufen)
            return;

        _logger.LogInformation("API-Anmeldung ist abgelaufen; Anmeldedialog wird geöffnet.");
        AnmeldenAsync().OhneWarten(_logger, "Erneut anmelden");
    });
}
