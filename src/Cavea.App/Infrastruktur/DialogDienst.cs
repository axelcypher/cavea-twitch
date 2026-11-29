using System.Windows;
using Cavea.App.Anmeldung;
using Cavea.App.Fluestern;
using Cavea.App.Kanaele;
using Cavea.App.Konfiguration;
using Cavea.App.Updates;
using Cavea.App.Web;
using Cavea.Core.Kanaele;
using Cavea.Core.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;

namespace Cavea.App.Infrastruktur;

/// <summary>
/// Öffnet Dialoge und Nebenfenster mit ViewModels aus dem DI-Container. Modale Dialoge gehören dem gerade
/// aktiven Fenster; vor dem Hauptfenster (Einrichtung, Anmeldung) stehen sie mittig und in der Taskleiste.
/// </summary>
public sealed class DialogDienst : IDialogDienst
{
    private readonly IServiceProvider _dienste;
    private FluesternFenster? _fluestern;
    private KanalpunkteFenster? _kanalpunkte;

    /// <summary>Initialisiert den Dialogdienst mit der Dienstauflösung.</summary>
    public DialogDienst(IServiceProvider dienste) => _dienste = dienste;

    /// <inheritdoc />
    public bool EinrichtungZeigen() =>
        Modal(new EinrichtungFenster(Erzeugen<EinrichtungViewModel>()));

    /// <inheritdoc />
    public bool AnmeldungZeigen() =>
        Modal(new AnmeldungFenster(Erzeugen<AnmeldungViewModel>()));

    /// <inheritdoc />
    public bool WebAnmeldungZeigen() =>
        Modal(new WebAnmeldungFenster(Erzeugen<WebAnmeldungViewModel>()));

    /// <inheritdoc />
    public Kanal? KanalAbfragen(string titel, string beschriftung)
    {
        var viewModel = Erzeugen<KanalOeffnenViewModel>();
        viewModel.Titel = titel;
        viewModel.Beschriftung = beschriftung;
        return Modal(new KanalOeffnenFenster(viewModel)) ? viewModel.Ergebnis : null;
    }

    /// <inheritdoc />
    public void KanallisteVerwaltenZeigen() =>
        Modal(new KanallisteVerwaltenFenster(Erzeugen<KanallisteVerwaltenViewModel>()));

    /// <inheritdoc />
    public void EinstellungenZeigen() =>
        Modal(new EinstellungenFenster(Erzeugen<EinstellungenViewModel>()));

    /// <inheritdoc />
    public void FluesternZeigen(string? partnerLogin, string? partnerAnzeigename)
    {
        var viewModel = _dienste.GetRequiredService<FluesternViewModel>();
        if (!string.IsNullOrWhiteSpace(partnerLogin))
            viewModel.GespraechOeffnen(partnerLogin, partnerAnzeigename);

        if (_fluestern is null)
        {
            _fluestern = new FluesternFenster(viewModel);
            Nebenfenster(_fluestern);
            _fluestern.Closed += (_, _) => _fluestern = null;
        }

        Nachvorne(_fluestern);
    }

    /// <inheritdoc />
    public void KanalpunkteZeigen(Kanal kanal)
    {
        ArgumentNullException.ThrowIfNull(kanal);
        if (_kanalpunkte is null)
        {
            var viewModel = Erzeugen<KanalpunkteViewModel>();
            viewModel.Kanal = kanal;
            _kanalpunkte = new KanalpunkteFenster(viewModel);
            Nebenfenster(_kanalpunkte);
            _kanalpunkte.Closed += (_, _) => _kanalpunkte = null;
        }
        else if (_kanalpunkte.DataContext is KanalpunkteViewModel offen)
        {
            offen.Kanal = kanal;
        }

        Nachvorne(_kanalpunkte);
    }

    /// <inheritdoc />
    public UpdateWahl UpdateBestaetigen(UpdateRelease release, string aktuell, bool installierbar)
    {
        var viewModel = new UpdateBestaetigungViewModel(release, aktuell, installierbar, AppVersion.Build);
        Modal(new UpdateBestaetigungFenster(viewModel));
        return viewModel.Wahl;
    }

    /// <inheritdoc />
    public string? DateiWaehlen(string titel, string filter, string? startPfad)
    {
        var dialog = new OpenFileDialog { Title = titel, Filter = filter, CheckFileExists = true };
        if (!string.IsNullOrWhiteSpace(startPfad) && Path.IsPathRooted(startPfad))
        {
            dialog.InitialDirectory = Path.GetDirectoryName(startPfad);
            dialog.FileName = Path.GetFileName(startPfad);
        }

        return dialog.ShowDialog(AktivesFenster()) == true ? dialog.FileName : null;
    }

    /// <inheritdoc />
    public string? WertAbfragen(string titel, string beschriftung)
    {
        var viewModel = new WertEingabeViewModel { Titel = titel, Beschriftung = beschriftung };
        var bestaetigt = Modal(new WertEingabeFenster(viewModel));
        var ergebnis = viewModel.ErgebnisAbholen();
        return bestaetigt ? ergebnis : null;
    }

    /// <inheritdoc />
    public void Fehler(string titel, string meldung)
    {
        if (AktivesFenster() is { } besitzer)
            MessageBox.Show(besitzer, meldung, titel, MessageBoxButton.OK, MessageBoxImage.Warning);
        else
            MessageBox.Show(meldung, titel, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <inheritdoc />
    public bool Bestaetigen(string titel, string frage)
    {
        var antwort = AktivesFenster() is { } besitzer
            ? MessageBox.Show(besitzer, frage, titel, MessageBoxButton.YesNo, MessageBoxImage.Question)
            : MessageBox.Show(frage, titel, MessageBoxButton.YesNo, MessageBoxImage.Question);
        return antwort == MessageBoxResult.Yes;
    }

    /// <inheritdoc />
    public void NebenfensterSchliessen()
    {
        _fluestern?.Close();
        _kanalpunkte?.Close();
    }

    /// <summary>Frisches Dialog-ViewModel; nicht vom Container verfolgt, das Fenster gibt es frei.</summary>
    private T Erzeugen<T>() => ActivatorUtilities.CreateInstance<T>(_dienste);

    private static Window? AktivesFenster()
    {
        var fenster = Application.Current?.Windows.OfType<Window>().FirstOrDefault(f => f.IsActive)
                      ?? Application.Current?.MainWindow;
        return fenster is { IsVisible: true } ? fenster : null;
    }

    private static void Besitzer(Window fenster)
    {
        if (AktivesFenster() is { } besitzer && besitzer != fenster)
        {
            fenster.Owner = besitzer;
            fenster.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            fenster.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            fenster.ShowInTaskbar = true;
        }
    }

    /// <summary>Nebenfenster gehören dem Hauptfenster, damit sie nicht mit einem Dialog verschwinden.</summary>
    private static void Nebenfenster(Window fenster)
    {
        if (Application.Current?.MainWindow is { IsVisible: true } haupt && haupt != fenster)
        {
            fenster.Owner = haupt;
            return;
        }

        fenster.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        fenster.ShowInTaskbar = true;
    }

    private static bool Modal(Window fenster)
    {
        Besitzer(fenster);
        return DialogVerbindung.ModalZeigen(fenster);
    }

    private static void Nachvorne(Window fenster)
    {
        if (!fenster.IsVisible)
            fenster.Show();
        if (fenster.WindowState == WindowState.Minimized)
            fenster.WindowState = WindowState.Normal;
        fenster.Activate();
    }
}
