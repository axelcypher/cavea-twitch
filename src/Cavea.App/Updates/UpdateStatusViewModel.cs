using Cavea.App.Infrastruktur;
using Cavea.Core.Updates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Updates;

/// <summary>
/// Die Karte „Status“ im Abschnitt „Updates“ der Einstellungen: installierte und gefundene Version, Tätigkeit mit
/// Fortschritt, letzte Fehler, Zugang, „Jetzt prüfen“, „x.y.z installieren …“ und die Release-Seite.
/// </summary>
/// <remarks>Lebt so lange wie das Einstellungsfenster; nur auf dem UI-Thread verwenden.</remarks>
public sealed partial class UpdateStatusViewModel : ObservableObject, IDisposable
{
    private readonly IUpdateDienst _dienst;
    private readonly IUiThread _ui;
    private readonly IBrowserStarter _browser;
    private readonly TimeProvider _zeit;
    private readonly ILogger _logger;

    public UpdateStatusViewModel(IUpdateDienst dienst, IUiThread ui, IBrowserStarter browser, TimeProvider zeit, ILogger logger)
    {
        _dienst = dienst;
        _ui = ui;
        _browser = browser;
        _zeit = zeit;
        _logger = logger;
        Status = dienst.Status;
        _dienst.StatusGeaendert += BeiStatusGeaendert;
    }

    /// <summary>Der zuletzt gemeldete Zustand.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstalliertText), nameof(VerfuegbarText), nameof(IstVerfuegbar), nameof(TaetigkeitText), nameof(Fortschritt),
        nameof(FortschrittSichtbar), nameof(LetzterFehlerText), nameof(InstallFehlerText), nameof(ZugangText), nameof(TokenFehlt), nameof(InstallierenText))]
    [NotifyCanExecuteChangedFor(nameof(JetztPruefenCommand), nameof(InstallierenCommand))]
    public partial UpdateStatus Status { get; private set; }

    /// <summary>Warum „Jetzt prüfen“ oder „Installieren“ gerade nicht ging.</summary>
    [ObservableProperty]
    public partial string? AktionsFehler { get; private set; }

    public string InstalliertText => $"Installiert: Cavea {Status.Aktuell}";

    public string VerfuegbarText => UpdateTexte.Verfuegbar(Status, _zeit.LocalTimeZone);

    public bool IstVerfuegbar => Status.Verfuegbar is not null;

    public string? TaetigkeitText => UpdateTexte.Taetigkeit(Status);

    public double Fortschritt => UpdateTexte.Fortschritt(Status) ?? 0;

    public bool FortschrittSichtbar => UpdateTexte.Fortschritt(Status) is not null;

    public string? LetzterFehlerText => Status.LetzterFehler is { } f ? $"Die letzte Prüfung ist gescheitert: {f}" : null;

    public string? InstallFehlerText => Status.InstallFehler is { } f ? $"Das Update wurde nicht installiert: {f}" : null;

    public string ZugangText => UpdateTexte.Zugang(Status);

    /// <summary>Ob die letzte Prüfung ohne Token lief; dann steht der <c>cmdkey</c>-Befehl darunter.</summary>
    public bool TokenFehlt => Status.TokenGenutzt == false;

    public static string CmdkeyBefehl => UpdateTexte.CmdkeyBefehl;

    public string InstallierenText => UpdateTexte.Installieren(Status);

    public void Dispose() => _dienst.StatusGeaendert -= BeiStatusGeaendert;

    private bool Ruht() => Status.Taetigkeit is UpdateTaetigkeit.Ruht or UpdateTaetigkeit.Prueft;

    private bool KannInstallieren() => Status.Verfuegbar is not null && Status.Taetigkeit == UpdateTaetigkeit.Ruht;

    [RelayCommand(CanExecute = nameof(Ruht))]
    private void JetztPruefen() => Ausfuehren(_dienst.Pruefen);

    /// <summary>Öffnet die Rückfrage (bei einer Kopie ohne Installer bietet sie die Release-Seite an).</summary>
    [RelayCommand(CanExecute = nameof(KannInstallieren))]
    private void Installieren() => Ausfuehren(_dienst.Fragen);

    [RelayCommand]
    private void ReleaseSeite()
    {
        var adresse = Status.Verfuegbar?.Seite ?? Status.ReleaseSeite;
        if (!Uri.TryCreate(adresse, UriKind.Absolute, out var uri) || !_browser.Oeffnen(uri))
            AktionsFehler = $"{adresse} ließ sich nicht öffnen.";
    }

    private void Ausfuehren(Action aktion)
    {
        AktionsFehler = null;
        try
        {
            aktion();
        }
        catch (UpdateFehler ex)
        {
            _logger.LogInformation("Update-Aktion abgelehnt: {Grund}", ex.Message);
            AktionsFehler = ex.Message;
        }
    }

    private void BeiStatusGeaendert(object? sender, EventArgs e)
    {
        var status = _dienst.Status;
        _ui.Ausfuehren(() => Status = status);
    }
}
