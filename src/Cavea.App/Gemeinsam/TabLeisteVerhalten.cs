using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Cavea.App.Gemeinsam;

/// <summary>
/// Überlauf von Tab-Leisten: Das Mausrad scrollt waagerecht, und der ausgewählte Tab wird nach jedem Wechsel in den
/// sichtbaren Bereich geholt, auch wenn mehr Tabs offen sind, als in die Leiste passen.
/// </summary>
public static class TabLeisteVerhalten
{
    /// <summary>Schaltet das Verhalten für eine Liste ein.</summary>
    public static readonly DependencyProperty AktivProperty = DependencyProperty.RegisterAttached(
        "Aktiv", typeof(bool), typeof(TabLeisteVerhalten), new PropertyMetadata(false, BeiAktivGeaendert));

    /// <summary>So viele Pixel scrollt eine Raststufe des Mausrads.</summary>
    public const double PixelJeRaste = 60;

    /// <summary>Liest, ob das Verhalten aktiv ist.</summary>
    public static bool GetAktiv(DependencyObject element) => (bool)element.GetValue(AktivProperty);

    /// <summary>Schaltet das Verhalten ein oder aus.</summary>
    public static void SetAktiv(DependencyObject element, bool wert) => element.SetValue(AktivProperty, wert);

    /// <summary>Holt den ausgewählten Eintrag in den sichtbaren Bereich.</summary>
    public static void AuswahlZeigen(ListBox liste)
    {
        ArgumentNullException.ThrowIfNull(liste);
        if (liste.SelectedItem is { } eintrag)
            liste.ScrollIntoView(eintrag);
    }

    private static void BeiAktivGeaendert(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListBox liste)
            return;

        if (e.NewValue is true)
        {
            liste.SelectionChanged += BeiAuswahl;
            liste.Loaded += BeiGeladen;
            liste.PreviewMouseWheel += BeiMausrad;
        }
        else
        {
            liste.SelectionChanged -= BeiAuswahl;
            liste.Loaded -= BeiGeladen;
            liste.PreviewMouseWheel -= BeiMausrad;
        }
    }

    private static void BeiAuswahl(object sender, SelectionChangedEventArgs e) => Spaeter((ListBox)sender);

    private static void BeiGeladen(object sender, RoutedEventArgs e) => Spaeter((ListBox)sender);

    // Neue Tabs haben beim Auswählen noch keinen Container; nach dem Layout gibt es ihn.
    private static void Spaeter(ListBox liste) =>
        liste.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => AuswahlZeigen(liste));

    private static void BeiMausrad(object sender, MouseWheelEventArgs e)
    {
        if (Bildlauf((DependencyObject)sender) is not { ScrollableWidth: > 0 } bildlauf)
            return;

        bildlauf.ScrollToHorizontalOffset(bildlauf.HorizontalOffset - (e.Delta / (double)Mouse.MouseWheelDeltaForOneLine * PixelJeRaste));
        e.Handled = true;
    }

    private static ScrollViewer? Bildlauf(DependencyObject element)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            var kind = VisualTreeHelper.GetChild(element, i);
            if (kind is ScrollViewer gefunden)
                return gefunden;
            if (Bildlauf(kind) is { } tiefer)
                return tiefer;
        }

        return null;
    }
}
