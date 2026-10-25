using System.Net.Http;
using Cavea.App.Infrastruktur;
using Cavea.Core.Chat;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Anmeldung;

/// <summary>
/// Hält die API-Anmeldung am Leben: Eine abgelaufene oder beendete Anmeldung führt zurück in den Anmeldedialog;
/// danach verbinden sich Chat und Flüstern erneut.
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden; <see cref="ITwitchAnmeldung.ZugangGeaendert"/> wird hierher gebracht.</remarks>
public sealed class AnmeldungsKoordinator : IDisposable
{
    private readonly ITwitchAnmeldung _anmeldung;
    private readonly IChatDienst _chat;
    private readonly IFluesterDienst _fluestern;
    private readonly IDialogDienst _dialoge;
    private readonly IUiThread _ui;
    private readonly ILogger<AnmeldungsKoordinator> _logger;
    private bool _ueberwacht;
    private bool _dialogOffen;
    private bool _beendet;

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
        _anmeldung.ZugangGeaendert += BeiZugangGeaendert;
    }

    /// <summary>Zeigt den Anmeldedialog und verbindet danach Chat und Flüstern neu.</summary>
    /// <returns>true, wenn danach ein Zugang besteht.</returns>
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

    /// <summary>Baut Chat- und Flüsterverbindung auf, soweit sie getrennt sind; Fehler werden geloggt.</summary>
    public async Task VerbindenAsync()
    {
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
        _beendet = true;
        if (_ueberwacht)
            _anmeldung.ZugangGeaendert -= BeiZugangGeaendert;
        _ueberwacht = false;
    }

    private void BeiZugangGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(() =>
    {
        if (_beendet || _dialogOffen || _anmeldung.Zustand == AnmeldeZustand.Angemeldet)
            return;

        _logger.LogInformation("API-Anmeldung ist {Zustand}; Anmeldedialog wird geöffnet.", _anmeldung.Zustand);
        AnmeldenAsync().OhneWarten(_logger, "Erneut anmelden");
    });
}
