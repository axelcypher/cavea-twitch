using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cavea.App.Gemeinsam;

namespace Cavea.App.Streams;

/// <summary>
/// Tab-Leiste der Streams. Ansichtslogik für Drag &amp; Drop: einen Tab auf einen anderen ziehen ergibt einen
/// Multiview, an den Rand eines Tabs ziehen sortiert um.
/// </summary>
public partial class StreamTabLeiste : UserControl
{
    private Point _startpunkt;
    private StreamTabViewModel? _gezogen;
    private ListBoxItem? _zielEintrag;

    /// <summary>Erzeugt die Ansicht.</summary>
    public StreamTabLeiste() => InitializeComponent();

    private StreamBereichViewModel? ViewModel => DataContext as StreamBereichViewModel;

    private void Liste_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _startpunkt = e.GetPosition(Liste);
        _gezogen = EintragUnter(e.OriginalSource as DependencyObject)?.DataContext as StreamTabViewModel;
    }

    private void Liste_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _gezogen is null)
            return;

        var abstand = e.GetPosition(Liste) - _startpunkt;
        if (Math.Abs(abstand.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(abstand.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var gezogen = _gezogen;
        _gezogen = null;
        DragDrop.DoDragDrop(Liste, new DataObject(typeof(StreamTabViewModel), gezogen), DragDropEffects.Move);
        ZielZuruecksetzen();
    }

    private void Liste_DragOver(object sender, DragEventArgs e)
    {
        var (_, eintrag, zone) = Ablage(e);
        ZielSetzen(eintrag, zone);
        e.Effects = zone == AblageZone.Keine ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
    }

    private void Liste_DragLeave(object sender, DragEventArgs e) => ZielZuruecksetzen();

    private void Liste_Drop(object sender, DragEventArgs e)
    {
        var (quelle, eintrag, zone) = Ablage(e);
        ZielZuruecksetzen();
        if (quelle is null || eintrag?.DataContext is not StreamTabViewModel ziel || ViewModel is not { } vm)
            return;

        if (zone == AblageZone.Darauf)
            vm.Zusammenziehen(quelle, ziel);
        else if (zone != AblageZone.Keine)
            vm.TabVerschieben(quelle, TabZiehen.ZielIndex(vm.Tabs.IndexOf(quelle), vm.Tabs.IndexOf(ziel), zone));
        e.Handled = true;
    }

    private (StreamTabViewModel? Quelle, ListBoxItem? Eintrag, AblageZone Zone) Ablage(DragEventArgs e)
    {
        var quelle = e.Data.GetData(typeof(StreamTabViewModel)) as StreamTabViewModel;
        var eintrag = EintragUnter(e.OriginalSource as DependencyObject);
        if (quelle is null || eintrag is null || eintrag.DataContext == quelle)
            return (quelle, null, AblageZone.Keine);

        return (quelle, eintrag, TabZiehen.ZoneBestimmen(e.GetPosition(eintrag).X, eintrag.ActualWidth, zusammenziehenErlaubt: true));
    }

    private void ZielSetzen(ListBoxItem? eintrag, AblageZone zone)
    {
        if (_zielEintrag is not null && _zielEintrag != eintrag)
            TabZiehen.SetZone(_zielEintrag, AblageZone.Keine);
        _zielEintrag = eintrag;
        if (eintrag is not null)
            TabZiehen.SetZone(eintrag, zone);
    }

    private void ZielZuruecksetzen() => ZielSetzen(null, AblageZone.Keine);

    private ListBoxItem? EintragUnter(DependencyObject? element)
    {
        while (element is not null && element != Liste)
        {
            if (element is ListBoxItem eintrag)
                return eintrag;
            element = element is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }

        return null;
    }
}
