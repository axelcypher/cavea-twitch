using System.Collections.ObjectModel;
using System.Net.Http;
using Cavea.App.Infrastruktur;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Kanaele;

/// <summary>Ein Kanal der Kanalliste im Verwaltungsdialog.</summary>
/// <param name="Kanal">Der Kanal.</param>
/// <param name="Rang">Position in der Rangfolge, ab 1.</param>
/// <param name="IstLive">Ob der Kanal laut Live-Status gerade sendet.</param>
public sealed record KanalEintragViewModel(Kanal Kanal, int Rang, bool IstLive)
{
    public string Name => Kanal.Anzeigename;

    public string Beschreibung => $"{Rang}. {Kanal.Anzeigename}{(IstLive ? ", live" : string.Empty)}";
}

/// <summary>Ein gefolgter Kanal, der importiert werden kann.</summary>
public sealed partial class ImportKandidatViewModel : ObservableObject
{
    public ImportKandidatViewModel(Kanal kanal) => Kanal = kanal;

    public Kanal Kanal { get; }

    public string Name => Kanal.Anzeigename;

    [ObservableProperty]
    public partial bool IstAusgewaehlt { get; set; }
}

/// <summary>
/// Dialog „Kanalliste verwalten“: Kanäle hinzufügen und entfernen, Rangfolge per Knopf oder Drag &amp; Drop
/// ändern und gefolgte Kanäle importieren.
/// </summary>
public sealed partial class KanallisteVerwaltenViewModel : DialogViewModel, IDisposable
{
    private readonly IKanalliste _kanalliste;
    private readonly IKanalAufloeser _aufloeser;
    private readonly ILiveStatusDienst _liveStatus;
    private readonly IUiThread _ui;
    private readonly ILogger<KanallisteVerwaltenViewModel> _logger;
    private readonly CancellationTokenSource _abbruch = new();
    private readonly List<ImportKandidatViewModel> _alleKandidaten = [];
    private bool _gestartet;

    public KanallisteVerwaltenViewModel(
        IKanalliste kanalliste,
        IKanalAufloeser aufloeser,
        ILiveStatusDienst liveStatus,
        IUiThread ui,
        ILogger<KanallisteVerwaltenViewModel> logger)
    {
        _kanalliste = kanalliste;
        _aufloeser = aufloeser;
        _liveStatus = liveStatus;
        _ui = ui;
        _logger = logger;
    }

    /// <summary>Kanalliste in Rangfolge.</summary>
    public ObservableCollection<KanalEintragViewModel> Eintraege { get; } = [];

    /// <summary>Gefolgte Kanäle, gefiltert nach <see cref="ImportFilter"/>.</summary>
    public ObservableCollection<ImportKandidatViewModel> ImportKandidaten { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(HochCommand), nameof(RunterCommand), nameof(EntfernenCommand))]
    public partial KanalEintragViewModel? Ausgewaehlt { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(HinzufuegenCommand))]
    public partial string NeuerKanal { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? Fehler { get; set; }

    [ObservableProperty]
    public partial string? Hinweis { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(HinzufuegenCommand), nameof(HochCommand), nameof(RunterCommand), nameof(EntfernenCommand), nameof(GefolgteLadenCommand), nameof(ImportierenCommand))]
    public partial bool Arbeitet { get; set; }

    [ObservableProperty]
    public partial string ImportFilter { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ImportGeladen { get; set; }

    /// <summary>Meldet die Änderungen der Kanalliste an und baut die Anzeige auf.</summary>
    public void Starten()
    {
        if (_gestartet)
            return;
        _gestartet = true;
        _kanalliste.Geaendert += BeiKanallisteGeaendert;
        Neuaufbau();
    }

    /// <summary>Verschiebt einen Eintrag an eine neue Position (Drag &amp; Drop).</summary>
    public async Task VerschiebenAsync(KanalEintragViewModel eintrag, int zielIndex)
    {
        ArgumentNullException.ThrowIfNull(eintrag);
        var index = Eintraege.IndexOf(eintrag);
        zielIndex = Math.Clamp(zielIndex, 0, Math.Max(0, Eintraege.Count - 1));
        if (index < 0 || index == zielIndex || Arbeitet)
            return;

        await AusfuehrenAsync(ct => _kanalliste.VerschiebenAsync(eintrag.Kanal.Id, zielIndex, ct), eintrag.Kanal.Id);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_gestartet)
            _kanalliste.Geaendert -= BeiKanallisteGeaendert;
        _gestartet = false;
        _abbruch.Cancel();
        _abbruch.Dispose();
    }

    partial void OnImportFilterChanged(string value) => KandidatenFiltern();

    partial void OnNeuerKanalChanged(string value) => Fehler = null;

    [RelayCommand(CanExecute = nameof(KannHinzufuegen))]
    private async Task HinzufuegenAsync()
    {
        var eingabe = NeuerKanal.Trim();
        Fehler = null;
        Hinweis = null;
        await AusfuehrenAsync(
            async ct =>
            {
                var kanal = await _aufloeser.AufloesenAsync(eingabe, ct);
                if (kanal is null)
                {
                    Fehler = $"Einen Kanal „{eingabe}“ gibt es nicht.";
                    return;
                }

                if (_kanalliste.Eintraege.Any(k => k.Id == kanal.Id))
                {
                    Hinweis = $"{kanal.Anzeigename} steht schon in der Kanalliste.";
                    return;
                }

                await _kanalliste.HinzufuegenAsync(kanal, ct);
                NeuerKanal = string.Empty;
                Hinweis = $"{kanal.Anzeigename} hinzugefügt.";
            },
            null);
    }

    private bool KannHinzufuegen() => !Arbeitet && !string.IsNullOrWhiteSpace(NeuerKanal);

    [RelayCommand(CanExecute = nameof(KannEntfernen))]
    private async Task EntfernenAsync(KanalEintragViewModel? eintrag)
    {
        eintrag ??= Ausgewaehlt;
        if (eintrag is null)
            return;

        var index = Eintraege.IndexOf(eintrag);
        var nachfolger = index + 1 < Eintraege.Count ? Eintraege[index + 1] : index > 0 ? Eintraege[index - 1] : null;
        await AusfuehrenAsync(ct => _kanalliste.EntfernenAsync(eintrag.Kanal.Id, ct), nachfolger?.Kanal.Id);
    }

    private bool KannEntfernen(KanalEintragViewModel? eintrag) => !Arbeitet && (eintrag ?? Ausgewaehlt) is not null;

    [RelayCommand(CanExecute = nameof(KannHoch))]
    private async Task HochAsync(KanalEintragViewModel? eintrag)
    {
        eintrag ??= Ausgewaehlt;
        if (eintrag is not null)
            await VerschiebenAsync(eintrag, Eintraege.IndexOf(eintrag) - 1);
    }

    private bool KannHoch(KanalEintragViewModel? eintrag) =>
        !Arbeitet && (eintrag ?? Ausgewaehlt) is { } e && Eintraege.IndexOf(e) > 0;

    [RelayCommand(CanExecute = nameof(KannRunter))]
    private async Task RunterAsync(KanalEintragViewModel? eintrag)
    {
        eintrag ??= Ausgewaehlt;
        if (eintrag is not null)
            await VerschiebenAsync(eintrag, Eintraege.IndexOf(eintrag) + 1);
    }

    private bool KannRunter(KanalEintragViewModel? eintrag) =>
        !Arbeitet && (eintrag ?? Ausgewaehlt) is { } e && Eintraege.IndexOf(e) is var i && i >= 0 && i < Eintraege.Count - 1;

    [RelayCommand(CanExecute = nameof(NichtBeschaeftigt))]
    private async Task GefolgteLadenAsync()
    {
        Fehler = null;
        Hinweis = null;
        await AusfuehrenAsync(
            async ct =>
            {
                var gefolgt = await _aufloeser.GefolgteKanaeleAsync(ct);
                var vorhanden = _kanalliste.Eintraege.Select(k => k.Id).ToHashSet(StringComparer.Ordinal);
                _alleKandidaten.Clear();
                _alleKandidaten.AddRange(gefolgt
                    .Where(k => !vorhanden.Contains(k.Id))
                    .DistinctBy(k => k.Id)
                    .OrderBy(k => k.Anzeigename, StringComparer.CurrentCultureIgnoreCase)
                    .Select(k => new ImportKandidatViewModel(k)));
                ImportGeladen = true;
                KandidatenFiltern();
                Hinweis = _alleKandidaten.Count == 0
                    ? "Alle gefolgten Kanäle stehen schon in der Kanalliste."
                    : $"{_alleKandidaten.Count} gefolgte Kanäle stehen noch nicht in der Kanalliste.";
            },
            null);
    }

    [RelayCommand]
    private void AlleAuswaehlen()
    {
        foreach (var kandidat in ImportKandidaten)
            kandidat.IstAusgewaehlt = true;
    }

    [RelayCommand]
    private void KeineAuswaehlen()
    {
        foreach (var kandidat in _alleKandidaten)
            kandidat.IstAusgewaehlt = false;
    }

    [RelayCommand(CanExecute = nameof(NichtBeschaeftigt))]
    private async Task ImportierenAsync()
    {
        var auswahl = _alleKandidaten.Where(k => k.IstAusgewaehlt).ToList();
        if (auswahl.Count == 0)
        {
            Hinweis = "Wähle zuerst Kanäle aus.";
            return;
        }

        Fehler = null;
        await AusfuehrenAsync(
            async ct =>
            {
                foreach (var kandidat in auswahl)
                {
                    await _kanalliste.HinzufuegenAsync(kandidat.Kanal, ct);
                    _alleKandidaten.Remove(kandidat);
                }

                KandidatenFiltern();
                Hinweis = auswahl.Count == 1 ? "1 Kanal hinzugefügt." : $"{auswahl.Count} Kanäle hinzugefügt.";
            },
            null);
    }

    private bool NichtBeschaeftigt() => !Arbeitet;

    [RelayCommand]
    private void Fertig() => Schliessen(true);

    private async Task AusfuehrenAsync(Func<CancellationToken, Task> aktion, string? auswahlNachher)
    {
        Arbeitet = true;
        try
        {
            await aktion(_abbruch.Token);
            Neuaufbau(auswahlNachher);
        }
        catch (OperationCanceledException) when (_abbruch.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is TwitchFehler or HttpRequestException or IOException)
        {
            _logger.LogWarning(ex, "Änderung der Kanalliste fehlgeschlagen.");
            Fehler = ex switch
            {
                TwitchFehler => ex.Message,
                HttpRequestException => "Twitch ist gerade nicht erreichbar.",
                _ => $"Die Kanalliste ließ sich nicht speichern: {ex.Message}",
            };
        }
        finally
        {
            Arbeitet = false;
        }
    }

    private void Neuaufbau(string? auswahlId = null)
    {
        auswahlId ??= Ausgewaehlt?.Kanal.Id;
        var live = _liveStatus.Aktuell;
        Eintraege.Clear();
        var rang = 1;
        foreach (var kanal in _kanalliste.Eintraege)
            Eintraege.Add(new KanalEintragViewModel(kanal, rang++, live.TryGetValue(kanal.Id, out var s) && s.IstLive));

        Ausgewaehlt = auswahlId is null ? null : Eintraege.FirstOrDefault(e => e.Kanal.Id == auswahlId);
        HochCommand.NotifyCanExecuteChanged();
        RunterCommand.NotifyCanExecuteChanged();
        EntfernenCommand.NotifyCanExecuteChanged();
    }

    private void KandidatenFiltern()
    {
        var filter = ImportFilter.Trim();
        ImportKandidaten.Clear();
        foreach (var kandidat in _alleKandidaten.Where(k => filter.Length == 0
                     || k.Kanal.Anzeigename.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                     || k.Kanal.Login.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            ImportKandidaten.Add(kandidat);
    }

    private void BeiKanallisteGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(() =>
    {
        if (_gestartet && !Arbeitet)
            Neuaufbau();
    });
}
