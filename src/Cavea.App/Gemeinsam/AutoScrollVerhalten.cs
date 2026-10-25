using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Cavea.App.Gemeinsam;

/// <summary>
/// Auto-Scroll für Chat-Listen: Neue Einträge scrollen ans Ende, solange der Nutzer unten ist. Scrollt er hoch,
/// wird <see cref="IstPausiertProperty"/> true; setzt das ViewModel es zurück, springt die Liste wieder ans Ende.
/// </summary>
public static class AutoScrollVerhalten
{
    /// <summary>Schaltet das Verhalten für eine ItemsControl ein.</summary>
    public static readonly DependencyProperty AktivProperty = DependencyProperty.RegisterAttached(
        "Aktiv", typeof(bool), typeof(AutoScrollVerhalten), new PropertyMetadata(false, BeiAktivGeaendert));

    /// <summary>Zweiseitig an das ViewModel gebunden: pausiert, solange der Nutzer nicht am Ende ist.</summary>
    public static readonly DependencyProperty IstPausiertProperty = DependencyProperty.RegisterAttached(
        "IstPausiert", typeof(bool), typeof(AutoScrollVerhalten),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, BeiPausiertGeaendert));

    private static readonly DependencyProperty ZustandProperty = DependencyProperty.RegisterAttached(
        "Zustand", typeof(Zustand), typeof(AutoScrollVerhalten), new PropertyMetadata(null));

    /// <summary>Liest, ob automatisches Scrollen aktiviert ist.</summary>
    public static bool GetAktiv(DependencyObject element) => (bool)element.GetValue(AktivProperty);

    /// <summary>Aktiviert oder deaktiviert automatisches Scrollen.</summary>
    public static void SetAktiv(DependencyObject element, bool wert) => element.SetValue(AktivProperty, wert);

    /// <summary>Liest, ob automatisches Scrollen pausiert ist.</summary>
    public static bool GetIstPausiert(DependencyObject element) => (bool)element.GetValue(IstPausiertProperty);

    /// <summary>Setzt den Pausenzustand des automatischen Scrollens.</summary>
    public static void SetIstPausiert(DependencyObject element, bool wert) => element.SetValue(IstPausiertProperty, wert);

    private static void BeiAktivGeaendert(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ItemsControl liste)
            return;

        if (e.NewValue is true)
        {
            var zustand = new Zustand(liste);
            liste.SetValue(ZustandProperty, zustand);
            zustand.Anmelden();
        }
        else if (liste.GetValue(ZustandProperty) is Zustand zustand)
        {
            zustand.Abmelden();
            liste.ClearValue(ZustandProperty);
        }
    }

    private static void BeiPausiertGeaendert(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && d.GetValue(ZustandProperty) is Zustand zustand)
            zustand.AnsEndePlanen();
    }

    private sealed class Zustand(ItemsControl liste)
    {
        private ScrollViewer? _scroller;
        private bool _geplant;
        private bool _scrolltSelbst;

        /// <summary>Registriert die Ereignisse für automatisches Scrollen.</summary>
        public void Anmelden()
        {
            liste.Loaded += BeiGeladen;
            liste.Unloaded += BeiEntladen;
            ((INotifyCollectionChanged)liste.Items).CollectionChanged += BeiEintraegenGeaendert;
            if (liste.IsLoaded)
                BeiGeladen(liste, new RoutedEventArgs());
        }

        /// <summary>Entfernt die Ereignisse für automatisches Scrollen.</summary>
        public void Abmelden()
        {
            liste.Loaded -= BeiGeladen;
            liste.Unloaded -= BeiEntladen;
            ((INotifyCollectionChanged)liste.Items).CollectionChanged -= BeiEintraegenGeaendert;
            BeiEntladen(liste, new RoutedEventArgs());
        }

        /// <summary>Plant das Scrollen zum Ende der Chat-Liste.</summary>
        public void AnsEndePlanen()
        {
            if (_geplant)
                return;
            _geplant = true;
            liste.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                _geplant = false;
                if (_scroller is null || GetIstPausiert(liste) || _scroller.VerticalOffset >= _scroller.ScrollableHeight - 1)
                    return;

                // Das eigene Scrollen darf nicht als „Nutzer hat hochgescrollt“ gelten; die Marke fällt nach dem Layout.
                _scrolltSelbst = true;
                _scroller.ScrollToEnd();
                liste.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _scrolltSelbst = false);
            });
        }

        private void BeiGeladen(object sender, RoutedEventArgs e)
        {
            if (_scroller is not null)
                return;
            _scroller = ScrollerFinden(liste);
            if (_scroller is null)
                return;
            _scroller.ScrollChanged += BeiScroll;
            AnsEndePlanen();
        }

        private void BeiEntladen(object sender, RoutedEventArgs e)
        {
            if (_scroller is not null)
                _scroller.ScrollChanged -= BeiScroll;
            _scroller = null;
        }

        private void BeiEintraegenGeaendert(object? sender, NotifyCollectionChangedEventArgs e)
        {
            // Neue Quelle (anderer Chat-Tab) oder neue Einträge: am Ende bleiben, außer der Nutzer liest gerade oben.
            if (!GetIstPausiert(liste))
                AnsEndePlanen();
        }

        private void BeiScroll(object sender, ScrollChangedEventArgs e)
        {
            if (_scroller is null)
                return;

            var amEnde = _scroller.VerticalOffset >= _scroller.ScrollableHeight - 1;
            if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0)
            {
                // Inhalt gewachsen: nicht pausiert heißt, unten bleiben.
                if (!GetIstPausiert(liste) && !amEnde)
                    AnsEndePlanen();
                return;
            }

            if (_scrolltSelbst)
                return;

            if (GetIstPausiert(liste) != !amEnde)
                SetIstPausiert(liste, !amEnde);
        }

        private static ScrollViewer? ScrollerFinden(DependencyObject element)
        {
            if (element is ScrollViewer scroller)
                return scroller;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                var gefunden = ScrollerFinden(VisualTreeHelper.GetChild(element, i));
                if (gefunden is not null)
                    return gefunden;
            }

            return null;
        }
    }
}
