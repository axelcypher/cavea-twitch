using System.Windows;
using System.Windows.Threading;
using Cavea.App.Infrastruktur;
using Cavea.App.Konfiguration;
using Cavea.App.Tests.Hilfen;

namespace Cavea.App.Tests.Konfiguration;

/// <summary>Der echte Dialog, modal auf dem gemeinsamen WPF-Testthread; nie parallel zu anderen Ansichtstests.</summary>
[Collection(WpfSammlung.Name)]
public sealed class WertEingabeFensterTests
{
    [Fact]
    public void Speichern_liefert_den_Wert_obwohl_das_Fenster_das_Feld_beim_Schliessen_leert() => WpfTestThread.Ausfuehren(() =>
    {
        var viewModel = new WertEingabeViewModel { Beschriftung = "Yamtrack: API-Token" };
        var fenster = Fenster(viewModel);

        // Wie im echten Ablauf: modal öffnen, tippen, „Speichern“ (über das Kommando der Schaltfläche).
        var bestaetigt = ModalBedienen(fenster, () =>
        {
            fenster.WertFeld.Password = "geheim";
            Assert.Equal("geheim", viewModel.Wert);
            viewModel.SpeichernCommand.Execute(null);
        });

        Assert.True(bestaetigt);
        Assert.Equal(string.Empty, fenster.WertFeld.Password);
        Assert.Equal("geheim", viewModel.ErgebnisAbholen());
        Assert.Null(viewModel.Ergebnis);
        Assert.Equal(string.Empty, viewModel.Wert);
    });

    [Fact]
    public void Abbrechen_liefert_nichts() => WpfTestThread.Ausfuehren(() =>
    {
        var viewModel = new WertEingabeViewModel { Beschriftung = "Yamtrack: API-Token" };
        var fenster = Fenster(viewModel);

        var bestaetigt = ModalBedienen(fenster, () =>
        {
            fenster.WertFeld.Password = "geheim";
            viewModel.AbbrechenCommand.Execute(null);
        });

        Assert.False(bestaetigt);
        Assert.Null(viewModel.ErgebnisAbholen());
    });

    [Fact]
    public void Ohne_Eingabe_laesst_sich_nicht_speichern()
    {
        var viewModel = new WertEingabeViewModel();
        Assert.False(viewModel.SpeichernCommand.CanExecute(null));

        viewModel.Wert = "x";
        Assert.True(viewModel.SpeichernCommand.CanExecute(null));
    }

    private static WertEingabeFenster Fenster(WertEingabeViewModel viewModel) => new(viewModel)
    {
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = -20000,
        Top = -20000,
        ShowActivated = false,
        ShowInTaskbar = false,
    };

    /// <summary>
    /// Öffnet das Fenster modal wie <c>DialogDienst</c> und führt <paramref name="bedienen"/> aus, sobald es geladen ist.
    /// Eine Frist schließt es, falls die Bedienung es nicht schließt, damit der Testthread nie hängt.
    /// </summary>
    private static bool ModalBedienen(Window fenster, Action bedienen)
    {
        Exception? fehler = null;
        var frist = new DispatcherTimer(TimeSpan.FromSeconds(20), DispatcherPriority.Normal, (_, _) => fenster.Close(), fenster.Dispatcher);
        fenster.Loaded += (_, _) => fenster.Dispatcher.InvokeAsync(
            () =>
            {
                try
                {
                    bedienen();
                }
                catch (Exception ex)
                {
                    fehler = ex;
                    fenster.Close();
                }
            },
            DispatcherPriority.Input);
        try
        {
            var ergebnis = DialogVerbindung.ModalZeigen(fenster);
            if (fehler is not null)
                throw new InvalidOperationException("Die Bedienung des Dialogs ist gescheitert.", fehler);
            return ergebnis;
        }
        finally
        {
            frist.Stop();
        }
    }
}
