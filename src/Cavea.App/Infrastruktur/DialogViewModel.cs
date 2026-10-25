using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cavea.App.Infrastruktur;

/// <summary>Basis für ViewModels von Dialogen, die sich selbst schließen können.</summary>
public abstract class DialogViewModel : ObservableObject
{
    /// <summary>Der Dialog soll schließen; das Argument ist das Dialogergebnis.</summary>
    public event EventHandler<bool>? SchliessenAngefordert;

    /// <summary>Fordert die Ansicht auf, den Dialog mit dem Ergebnis zu schließen.</summary>
    protected void Schliessen(bool ergebnis) => SchliessenAngefordert?.Invoke(this, ergebnis);
}

/// <summary>Verbindet ein Fenster mit seinem <see cref="DialogViewModel"/> (reine Ansichtslogik).</summary>
public static class DialogVerbindung
{
    private static readonly DependencyProperty IstModalProperty =
        DependencyProperty.RegisterAttached("IstModal", typeof(bool), typeof(DialogVerbindung), new PropertyMetadata(false));

    /// <summary>
    /// Setzt den DataContext, schließt das Fenster auf Anforderung des ViewModels, meldet beim Schließen alles
    /// wieder ab und gibt ein ViewModel frei, das <see cref="IDisposable"/> ist.
    /// </summary>
    public static void Verbinden(Window fenster, DialogViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(fenster);
        ArgumentNullException.ThrowIfNull(viewModel);

        void BeiAnforderung(object? sender, bool ergebnis)
        {
            // DialogResult schließt nur modal geöffnete Fenster; die übrigen werden schlicht geschlossen.
            if ((bool)fenster.GetValue(IstModalProperty))
                fenster.DialogResult = ergebnis;
            else
                fenster.Close();
        }

        void BeimSchliessen(object? sender, EventArgs e)
        {
            viewModel.SchliessenAngefordert -= BeiAnforderung;
            fenster.Closed -= BeimSchliessen;
            if (viewModel is IDisposable freigebbar)
                freigebbar.Dispose();
        }

        fenster.DataContext = viewModel;
        viewModel.SchliessenAngefordert += BeiAnforderung;
        fenster.Closed += BeimSchliessen;
    }

    /// <summary>Öffnet das Fenster modal und merkt sich das für <see cref="Verbinden"/>.</summary>
    public static bool ModalZeigen(Window fenster)
    {
        ArgumentNullException.ThrowIfNull(fenster);
        fenster.SetValue(IstModalProperty, true);
        return fenster.ShowDialog() == true;
    }
}
