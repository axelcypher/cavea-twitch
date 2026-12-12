using System.Windows;
using System.Windows.Controls;
using Cavea.App.Infrastruktur;

namespace Cavea.App.Konfiguration;

/// <summary>
/// Einstellungsfenster: links die Bereiche, rechts alle Abschnitte untereinander. Ein Klick auf einen Bereich
/// springt zu seinem Abschnitt; beim Blättern markiert die Navigation den Abschnitt, der oben steht.
/// </summary>
public partial class EinstellungenFenster : Window
{
    // Abstand von der Oberkante, ab dem ein Abschnitt als „oben“ gilt.
    private const double Schwelle = 32;

    // Ziel des letzten Sprungs; der dadurch ausgelöste Bildlauf ändert die Auswahl nicht.
    private double? _sprungziel;
    private bool _folgtBildlauf;

    /// <summary>Erzeugt das Fenster.</summary>
    public EinstellungenFenster(EinstellungenViewModel viewModel)
    {
        InitializeComponent();
        DialogVerbindung.Verbinden(this, viewModel);
        Navigation.SelectedIndex = 0;
    }

    // PasswordBox.Password lässt sich bewusst nicht binden; das Token geht nur in das ViewModel, nie in ein Log.
    private void BeiYamtrackTokenGeaendert(object sender, RoutedEventArgs e)
    {
        if (DataContext is EinstellungenViewModel viewModel)
            viewModel.YamtrackToken = YamtrackTokenFeld.Password;
    }

    private void BeiBereichGewaehlt(object sender, SelectionChangedEventArgs e)
    {
        if (_folgtBildlauf || !IsLoaded || Navigation.SelectedItem is not ListBoxItem { Tag: FrameworkElement abschnitt })
            return;
        if (Oben(abschnitt) is not double oben)
            return;

        var ziel = Math.Min(oben, Bildlauf.ScrollableHeight);
        if (Math.Abs(Bildlauf.VerticalOffset - ziel) < 1)
            return;
        _sprungziel = ziel;
        Bildlauf.ScrollToVerticalOffset(ziel);
    }

    private void BeiBildlauf(object sender, ScrollChangedEventArgs e)
    {
        // ScrollChanged steigt auf: Bildläufe der Eingabefelder im Inhalt zählen nicht.
        if (!ReferenceEquals(e.OriginalSource, Bildlauf))
            return;
        if (_sprungziel is double ziel)
        {
            _sprungziel = null;
            if (Math.Abs(Bildlauf.VerticalOffset - ziel) < 1)
                return;
        }

        if (e.VerticalChange == 0 && e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0)
            return;

        var eintraege = Navigation.Items.OfType<ListBoxItem>().ToList();
        if (eintraege.Count == 0)
            return;

        // Ganz unten gilt der letzte Abschnitt, auch wenn er die Oberkante nie erreicht.
        var aktuell = eintraege[0];
        if (Bildlauf.ScrollableHeight > 0 && Bildlauf.VerticalOffset >= Bildlauf.ScrollableHeight - 1)
        {
            aktuell = eintraege[^1];
        }
        else
        {
            foreach (var eintrag in eintraege)
            {
                if (eintrag.Tag is FrameworkElement abschnitt && Oben(abschnitt) is double oben && oben <= Bildlauf.VerticalOffset + Schwelle)
                    aktuell = eintrag;
            }
        }

        if (ReferenceEquals(Navigation.SelectedItem, aktuell))
            return;
        _folgtBildlauf = true;
        try
        {
            Navigation.SelectedItem = aktuell;
        }
        finally
        {
            _folgtBildlauf = false;
        }
    }

    /// <summary>Oberkante des Abschnitts im Bildlaufinhalt, oder nichts, solange er nicht eingehängt ist.</summary>
    private double? Oben(FrameworkElement abschnitt) =>
        abschnitt.IsVisible && abschnitt.IsDescendantOf(Seiteninhalt)
            ? abschnitt.TransformToAncestor(Seiteninhalt).Transform(new Point(0, 0)).Y
            : null;
}
