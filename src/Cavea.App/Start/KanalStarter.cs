using System.Net.Http;
using Cavea.App.Infrastruktur;
using Cavea.App.Streams;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Start;

/// <summary>
/// Öffnet einen Kanal, den ein anderes Programm per <see cref="Startbefehl"/> angefragt hat, als Stream-Tab im
/// Vordergrund (oder aktiviert seinen vorhandenen Tab).
/// </summary>
/// <remarks>
/// Ein Kanal der Kanalliste wird ohne Rückfrage bei Twitch geöffnet; jeder andere wird über Helix aufgelöst wie im Dialog
/// „Kanal öffnen“. Scheitert das, erklärt ein Fehlerdialog warum: Der Nutzer hat das Öffnen gerade selbst ausgelöst.
/// </remarks>
public sealed class KanalStarter
{
    private readonly IKanalliste _kanalliste;
    private readonly IKanalAufloeser _aufloeser;
    private readonly IKanalOeffner _oeffner;
    private readonly IDialogDienst _dialoge;
    private readonly ILogger<KanalStarter> _logger;

    /// <summary>Verbindet Kanalliste, Auflösung und Stream-Bereich.</summary>
    public KanalStarter(
        IKanalliste kanalliste,
        IKanalAufloeser aufloeser,
        IKanalOeffner oeffner,
        IDialogDienst dialoge,
        ILogger<KanalStarter> logger)
    {
        _kanalliste = kanalliste;
        _aufloeser = aufloeser;
        _oeffner = oeffner;
        _dialoge = dialoge;
        _logger = logger;
    }

    /// <summary>Öffnet den Kanal. Nur auf dem UI-Thread aufrufen.</summary>
    /// <param name="login">Geprüfter, kleingeschriebener Login.</param>
    /// <param name="ct">Abbruch, etwa beim Beenden von Cavea.</param>
    public async Task OeffnenAsync(string login, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(login);
        var kanal = _kanalliste.Eintraege.FirstOrDefault(k => string.Equals(k.Login, login, StringComparison.OrdinalIgnoreCase));
        if (kanal is null)
        {
            try
            {
                kanal = await _aufloeser.AufloesenAsync(login, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is TwitchFehler or HttpRequestException or OperationCanceledException)
            {
                _logger.LogWarning(ex, "Angefragter Kanal „{Login}“ ließ sich nicht auflösen.", login);
                _dialoge.Fehler("Kanal öffnen", $"Der Kanal „{login}“ ließ sich nicht öffnen:\n\n{Fehlertexte.Twitch(ex)}");
                return;
            }

            if (ct.IsCancellationRequested)
                return;
            if (kanal is null)
            {
                _logger.LogInformation("Angefragter Kanal „{Login}“ existiert nicht.", login);
                _dialoge.Fehler("Kanal öffnen", $"Einen Kanal „{login}“ gibt es nicht.");
                return;
            }
        }

        _logger.LogInformation("Öffne angefragten Kanal „{Login}“.", kanal.Login);
        _oeffner.Oeffnen(kanal);
    }
}
