using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Cavea.App.Streams;

/// <summary>
/// Hängt das mpv-Steuerelement eines Streams in die Ansicht. Zeigt eine andere Fläche (Tab ↔ Kachel,
/// Layoutwechsel) denselben Stream, übernimmt sie das vorhandene Steuerelement von der alten Fläche:
/// Es wird umgehängt, nie neu erzeugt, und sein Fenster-Handle bleibt bestehen.
/// </summary>
public sealed class StreamFlaeche : Decorator
{
    /// <summary>Das anzuzeigende Steuerelement (<see cref="StreamViewModel.Fenster"/>).</summary>
    public static readonly DependencyProperty FensterProperty = DependencyProperty.Register(
        nameof(Fenster), typeof(object), typeof(StreamFlaeche), new PropertyMetadata(null, BeiFensterGeaendert));

    /// <summary>Eingebettetes Fenster der Stream-Wiedergabe.</summary>
    public object? Fenster
    {
        get => GetValue(FensterProperty);
        set => SetValue(FensterProperty, value);
    }

    /// <summary>Löst das Element von seinem bisherigen Elternteil, damit es anderswo eingehängt werden kann.</summary>
    internal static void Abloesen(UIElement element)
    {
        switch (VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element))
        {
            case Decorator decorator when decorator.Child == element:
                decorator.Child = null;
                break;
            case Panel panel:
                panel.Children.Remove(element);
                break;
            case ContentControl inhalt when inhalt.Content == element:
                inhalt.Content = null;
                break;
        }
    }

    private static void BeiFensterGeaendert(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var flaeche = (StreamFlaeche)d;
        if (e.OldValue is UIElement alt && flaeche.Child == alt)
            flaeche.Child = null;

        if (e.NewValue is UIElement neu && flaeche.Child != neu)
        {
            Abloesen(neu);
            flaeche.Child = neu;
        }
    }
}
