using Cavea.App.Infrastruktur;
using Cavea.Core.Updates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Updates;

/// <summary>
/// Der Hinweis im Hauptfenster: eine Leiste einmal je Version (und wenn ein Update scheiterte), danach ein Eintrag
/// „Update x.y.z installieren …“ in der Statusleiste, solange es angeboten wird. Ein Klick öffnet die Rückfrage.
/// </summary>
/// <remarks>Lebt so lange wie die App; nur auf dem UI-Thread verwenden.</remarks>
public sealed partial class UpdateHinweisViewModel : ObservableObject, IDisposable
{
    private readonly IUpdateDienst _dienst;
    private readonly IUiThread _ui;
    private readonly IDialogDienst _dialoge;
    private readonly ILogger<UpdateHinweisViewModel> _logger;
    private int _installationen;
    private bool _gestartet;

    public UpdateHinweisViewModel(IUpdateDienst dienst, IUiThread ui, IDialogDienst dialoge, ILogger<UpdateHinweisViewModel> logger)
    {
        _dienst = dienst;
        _ui = ui;
        _dialoge = dialoge;
        _logger = logger;
        Status = dienst.Status;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EintragText), nameof(EintragSichtbar), nameof(LeisteKnopfText))]
    [NotifyCanExecuteChangedFor(nameof(InstallierenCommand))]
    public partial UpdateStatus Status { get; private set; }

    /// <summary>Ob die Leiste über dem Inhalt sichtbar ist.</summary>
    [ObservableProperty]
    public partial bool LeisteSichtbar { get; private set; }

    /// <summary>Text der Leiste.</summary>
    [ObservableProperty]
    public partial string LeisteText { get; private set; } = string.Empty;

    /// <summary>Ob die Leiste einen Fehler zeigt (Warnfarbe).</summary>
    [ObservableProperty]
    public partial bool LeisteIstFehler { get; private set; }

    /// <summary>Der Eintrag in der Statusleiste: was angeboten wird oder was gerade passiert.</summary>
    public string EintragText => UpdateTexte.Taetigkeit(Status) is { } taetigkeit && Status.Taetigkeit != UpdateTaetigkeit.Prueft
        ? taetigkeit
        : Status.Verfuegbar is { } r ? (Status.Installierbar ? $"Update {r.Version} installieren …" : $"Cavea {r.Version} herunterladen …") : string.Empty;

    public bool EintragSichtbar => EintragText.Length > 0;

    /// <summary>Text des Knopfs in der Leiste: immer die Handlung, nie ein Zwischenstand.</summary>
    public string LeisteKnopfText => Status.Installierbar ? "Installieren …" : "Herunterladen …";

    /// <summary>Ob die Rückfrage geöffnet werden kann: etwas wird angeboten und nichts läuft.</summary>
    private bool KannFragen() => Status.Verfuegbar is not null && Status.Taetigkeit is UpdateTaetigkeit.Ruht or UpdateTaetigkeit.Prueft;

    /// <summary>Meldet sich beim Updater an und startet ihn.</summary>
    public void Starten()
    {
        if (_gestartet)
            return;
        _gestartet = true;
        _dienst.Hinweis += BeiHinweis;
        _dienst.StatusGeaendert += BeiStatusGeaendert;
        Uebernehmen(_dienst.Status);
        _dienst.Starten();
    }

    public void Dispose()
    {
        _dienst.Hinweis -= BeiHinweis;
        _dienst.StatusGeaendert -= BeiStatusGeaendert;
    }

    [RelayCommand(CanExecute = nameof(KannFragen))]
    private void Installieren()
    {
        LeisteSichtbar = false;
        try
        {
            _dienst.Fragen();
        }
        catch (UpdateFehler ex)
        {
            _logger.LogInformation("Update-Rückfrage abgelehnt: {Grund}", ex.Message);
            _dialoge.Fehler("Update", ex.Message);
        }
    }

    [RelayCommand]
    private void Spaeter() => LeisteSichtbar = false;

    private void BeiHinweis(object? sender, UpdateHinweis hinweis) => _ui.Ausfuehren(() =>
    {
        if (hinweis.Verfuegbar is null)
        {
            LeisteSichtbar = false;
        }
        else if (hinweis.Ankuendigen)
        {
            LeisteText = $"Cavea {hinweis.Verfuegbar} ist verfügbar.";
            LeisteIstFehler = false;
            LeisteSichtbar = true;
        }
    });

    private void BeiStatusGeaendert(object? sender, EventArgs e)
    {
        var status = _dienst.Status;
        _ui.Ausfuehren(() => Uebernehmen(status));
    }

    private void Uebernehmen(UpdateStatus status)
    {
        Status = status;

        // Eine abgeschlossene Installation, die scheiterte, meldet die Leiste; die Rückfrage ist dann schon zu.
        if (status.Installationen > _installationen && status.Taetigkeit == UpdateTaetigkeit.Ruht)
        {
            _installationen = status.Installationen;
            if (status.InstallFehler is { } fehler)
            {
                LeisteText = $"Das Update wurde nicht installiert: {fehler}";
                LeisteIstFehler = true;
                LeisteSichtbar = true;
            }
        }
    }
}
