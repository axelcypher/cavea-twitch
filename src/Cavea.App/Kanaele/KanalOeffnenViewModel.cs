using System.Net.Http;
using Cavea.App.Infrastruktur;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Kanaele;

/// <summary>Dialog „Kanal öffnen“: löst Namen oder Adressen wie „twitch.tv/papaplatte“ in einen Kanal auf.</summary>
public sealed partial class KanalOeffnenViewModel : DialogViewModel, IDisposable
{
    private readonly IKanalAufloeser _aufloeser;
    private readonly ILogger<KanalOeffnenViewModel> _logger;
    private readonly CancellationTokenSource _abbruch = new();
    private bool _entsorgt;

    /// <summary>Initialisiert den Dialog zum Auflösen eines Kanals.</summary>
    public KanalOeffnenViewModel(IKanalAufloeser aufloeser, ILogger<KanalOeffnenViewModel> logger)
    {
        _aufloeser = aufloeser;
        _logger = logger;
    }

    /// <summary>Titel für die Anzeige.</summary>
    [ObservableProperty]
    public partial string Titel { get; set; } = "Kanal öffnen";

    /// <summary>Beschriftung des Eingabefelds zum Öffnen eines Kanals.</summary>
    [ObservableProperty]
    public partial string Beschriftung { get; set; } = "Kanalname oder Twitch-Adresse:";

    /// <summary>Aktueller Text im Eingabefeld.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OeffnenCommand))]
    public partial string Eingabe { get; set; } = string.Empty;

    /// <summary>Aktuelle Fehlermeldung für die Anzeige.</summary>
    [ObservableProperty]
    public partial string? Fehler { get; set; }

    /// <summary>Aufgelöster Kanal nach erfolgreichem Schließen.</summary>
    public Kanal? Ergebnis { get; private set; }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_entsorgt)
            return;
        _entsorgt = true;
        _abbruch.Cancel();
        _abbruch.Dispose();
    }

    partial void OnEingabeChanged(string value) => Fehler = null;

    [RelayCommand(CanExecute = nameof(KannOeffnen))]
    private async Task OeffnenAsync()
    {
        var eingabe = Eingabe.Trim();
        Fehler = null;
        try
        {
            var kanal = await _aufloeser.AufloesenAsync(eingabe, _abbruch.Token);
            if (kanal is null)
            {
                Fehler = $"Einen Kanal „{eingabe}“ gibt es nicht.";
                return;
            }

            Ergebnis = kanal;
            Schliessen(true);
        }
        catch (OperationCanceledException) when (_abbruch.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is TwitchFehler or HttpRequestException)
        {
            _logger.LogWarning(ex, "Kanal „{Eingabe}“ ließ sich nicht auflösen.", eingabe);
            Fehler = ex is TwitchFehler ? ex.Message : "Twitch ist gerade nicht erreichbar.";
        }
    }

    private bool KannOeffnen() => !string.IsNullOrWhiteSpace(Eingabe);

    [RelayCommand]
    private void Abbrechen() => Schliessen(false);
}
