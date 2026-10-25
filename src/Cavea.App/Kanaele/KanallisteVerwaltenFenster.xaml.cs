using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cavea.App.Gemeinsam;
using Cavea.App.Infrastruktur;

namespace Cavea.App.Kanaele;

/// <summary>Dialog „Kanalliste verwalten“. Ansichtslogik: Umsortieren per Drag &amp; Drop.</summary>
public partial class KanallisteVerwaltenFenster : Window
{
    private readonly KanallisteVerwaltenViewModel _viewModel;
    private Point _startpunkt;
    private KanalEintragViewModel? _gezogen;
    private ListBoxItem? _zielEintrag;

    /// <summary>Erzeugt das Fenster.</summary>
    public KanallisteVerwaltenFenster(KanallisteVerwaltenViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DialogVerbindung.Verbinden(this, viewModel);
        viewModel.Starten();
    }

    private void Liste_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _startpunkt = e.GetPosition(Liste);
        _gezogen = EintragUnter(e.OriginalSource as DependencyObject)?.DataContext as KanalEintragViewModel;
    }

    private void Liste_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _gezogen is null)
            return;

        var abstand = e.GetPosition(Liste) - _startpunkt;
        if (Math.Abs(abstand.Y) < SystemParameters.MinimumVerticalDragDistance
            && Math.Abs(abstand.X) < SystemParameters.MinimumHorizontalDragDistance)
            return;

        var gezogen = _gezogen;
        _gezogen = null;
        DragDrop.DoDragDrop(Liste, new DataObject(typeof(KanalEintragViewModel), gezogen), DragDropEffects.Move);
        ZielSetzen(null, AblageZone.Keine);
    }

    private void Liste_DragOver(object sender, DragEventArgs e)
    {
        var (_, eintrag, zone) = Ablage(e);
        ZielSetzen(eintrag, zone);
        e.Effects = zone == AblageZone.Keine ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
    }

    private void Liste_DragLeave(object sender, DragEventArgs e) => ZielSetzen(null, AblageZone.Keine);

    private async void Liste_Drop(object sender, DragEventArgs e)
    {
        var (quelle, eintrag, zone) = Ablage(e);
        ZielSetzen(null, AblageZone.Keine);
        e.Handled = true;
        if (quelle is null || eintrag?.DataContext is not KanalEintragViewModel ziel || zone == AblageZone.Keine)
            return;

        var index = TabZiehen.ZielIndex(_viewModel.Eintraege.IndexOf(quelle), _viewModel.Eintraege.IndexOf(ziel), zone);
        await _viewModel.VerschiebenAsync(quelle, index);
    }

    private (KanalEintragViewModel? Quelle, ListBoxItem? Eintrag, AblageZone Zone) Ablage(DragEventArgs e)
    {
        var quelle = e.Data.GetData(typeof(KanalEintragViewModel)) as KanalEintragViewModel;
        var eintrag = EintragUnter(e.OriginalSource as DependencyObject);
        if (quelle is null || eintrag is null || ReferenceEquals(eintrag.DataContext, quelle))
            return (quelle, null, AblageZone.Keine);
        return (quelle, eintrag, TabZiehen.ZoneBestimmen(e.GetPosition(eintrag).Y, eintrag.ActualHeight, zusammenziehenErlaubt: false));
    }

    private void ZielSetzen(ListBoxItem? eintrag, AblageZone zone)
    {
        if (_zielEintrag is not null && _zielEintrag != eintrag)
            TabZiehen.SetZone(_zielEintrag, AblageZone.Keine);
        _zielEintrag = eintrag;
        if (eintrag is not null)
            TabZiehen.SetZone(eintrag, zone);
    }

    private ListBoxItem? EintragUnter(DependencyObject? element)
    {
        while (element is not null && element != Liste)
        {
            if (element is ListBoxItem eintrag)
                return eintrag;
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }

        return null;
    }
}
