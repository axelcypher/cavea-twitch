using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Cavea.App.Gemeinsam;

/// <summary>Wo ein gezogener Eintrag landen würde.</summary>
public enum AblageZone
{
    /// <summary>Kein gültiges Ziel.</summary>
    Keine,

    /// <summary>Vor dem Ziel einfügen.</summary>
    Davor,

    /// <summary>Auf das Ziel ziehen, etwa Stream-Tabs zu einem Multiview.</summary>
    Darauf,

    /// <summary>Hinter dem Ziel einfügen.</summary>
    Dahinter,
}

/// <summary>Ergebnis von Drag &amp; Drop innerhalb einer Liste: welcher Eintrag wohin gezogen wurde.</summary>
/// <param name="Quelle">Datenobjekt des gezogenen Eintrags.</param>
/// <param name="Ziel">Datenobjekt des Eintrags, über dem losgelassen wurde.</param>
/// <param name="Zone">Davor, dahinter oder darauf.</param>
public sealed record Ablage(object Quelle, object Ziel, AblageZone Zone);

/// <summary>
/// Drag &amp; Drop innerhalb einer Liste (Tab-Leiste, Kanalliste) als angehängtes Verhalten: Das Verhalten ermittelt
/// Quelle, Ziel und Zone und übergibt eine <see cref="Ablage"/> an <see cref="BefehlProperty"/>. Während des Ziehens
/// zeigt <see cref="ZoneProperty"/> am Zieleintrag, wo er landen würde.
/// </summary>
public static class ZiehenVerhalten
{
    /// <summary>Befehl, der die <see cref="Ablage"/> bekommt; setzt man ihn, ist das Verhalten aktiv.</summary>
    public static readonly DependencyProperty BefehlProperty = DependencyProperty.RegisterAttached(
        "Befehl", typeof(ICommand), typeof(ZiehenVerhalten), new PropertyMetadata(null, BeiBefehlGeaendert));

    /// <summary>Richtung der Liste: waagerecht (Tab-Leiste) oder senkrecht (Kanalliste).</summary>
    public static readonly DependencyProperty AchseProperty = DependencyProperty.RegisterAttached(
        "Achse", typeof(Orientation), typeof(ZiehenVerhalten), new PropertyMetadata(Orientation.Horizontal));

    /// <summary>Ob die Mitte eines Eintrags „darauf ziehen“ bedeutet; sonst gibt es nur davor und dahinter.</summary>
    public static readonly DependencyProperty ZusammenziehenErlaubtProperty = DependencyProperty.RegisterAttached(
        "ZusammenziehenErlaubt", typeof(bool), typeof(ZiehenVerhalten), new PropertyMetadata(false));

    /// <summary>Zone am Eintrag unter der Maus, damit das Template sie anzeigen kann.</summary>
    public static readonly DependencyProperty ZoneProperty = DependencyProperty.RegisterAttached(
        "Zone", typeof(AblageZone), typeof(ZiehenVerhalten), new PropertyMetadata(AblageZone.Keine));

    private const string Datenformat = "Cavea.Ziehen";

    private static readonly DependencyProperty ZustandProperty = DependencyProperty.RegisterAttached(
        "Zustand", typeof(Zustand), typeof(ZiehenVerhalten), new PropertyMetadata(null));

    /// <summary>Liest den Befehl.</summary>
    public static ICommand? GetBefehl(DependencyObject element) => (ICommand?)element.GetValue(BefehlProperty);

    /// <summary>Setzt den Befehl.</summary>
    public static void SetBefehl(DependencyObject element, ICommand? wert) => element.SetValue(BefehlProperty, wert);

    /// <summary>Liest die Richtung der Liste.</summary>
    public static Orientation GetAchse(DependencyObject element) => (Orientation)element.GetValue(AchseProperty);

    /// <summary>Setzt die Richtung der Liste.</summary>
    public static void SetAchse(DependencyObject element, Orientation wert) => element.SetValue(AchseProperty, wert);

    /// <summary>Liest, ob „darauf ziehen“ erlaubt ist.</summary>
    public static bool GetZusammenziehenErlaubt(DependencyObject element) => (bool)element.GetValue(ZusammenziehenErlaubtProperty);

    /// <summary>Setzt, ob „darauf ziehen“ erlaubt ist.</summary>
    public static void SetZusammenziehenErlaubt(DependencyObject element, bool wert) => element.SetValue(ZusammenziehenErlaubtProperty, wert);

    /// <summary>Liest die angezeigte Zone eines Eintrags.</summary>
    public static AblageZone GetZone(DependencyObject element) => (AblageZone)element.GetValue(ZoneProperty);

    /// <summary>Setzt die angezeigte Zone eines Eintrags.</summary>
    public static void SetZone(DependencyObject element, AblageZone wert) => element.SetValue(ZoneProperty, wert);

    /// <summary>
    /// Ermittelt die Zone aus der Mausposition entlang der Achse: Mit Zusammenziehen fügen die äußeren Viertel davor bzw.
    /// dahinter ein und die Mitte zieht zusammen; ohne gibt es nur davor und dahinter.
    /// </summary>
    public static AblageZone ZoneBestimmen(double position, double laenge, bool zusammenziehenErlaubt)
    {
        if (laenge <= 0)
            return AblageZone.Keine;
        var anteil = position / laenge;
        if (!zusammenziehenErlaubt)
            return anteil < 0.5 ? AblageZone.Davor : AblageZone.Dahinter;
        return anteil < 0.25 ? AblageZone.Davor : anteil > 0.75 ? AblageZone.Dahinter : AblageZone.Darauf;
    }

    /// <summary>
    /// Endgültiger Index nach dem Verschieben von <paramref name="quelle"/> vor bzw. hinter <paramref name="ziel"/>
    /// (Indizes vor dem Verschieben), passend für <c>ObservableCollection.Move</c>.
    /// </summary>
    public static int ZielIndex(int quelle, int ziel, AblageZone zone)
    {
        var index = zone == AblageZone.Dahinter ? ziel + 1 : ziel;
        return quelle < index ? index - 1 : index;
    }

    private static void BeiBefehlGeaendert(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ItemsControl liste)
            return;

        var zustand = (Zustand?)liste.GetValue(ZustandProperty);
        if (e.NewValue is not null && zustand is null)
        {
            zustand = new Zustand(liste);
            liste.SetValue(ZustandProperty, zustand);
            zustand.Anmelden();
        }
        else if (e.NewValue is null && zustand is not null)
        {
            zustand.Abmelden();
            liste.ClearValue(ZustandProperty);
        }
    }

    /// <summary>Was gerade gezogen wird; nur innerhalb derselben Liste gültig.</summary>
    private sealed record Paket(ItemsControl Liste, object Daten);

    private sealed class Zustand(ItemsControl liste)
    {
        private Point _startpunkt;
        private object? _gezogen;
        private FrameworkElement? _zielEintrag;

        public void Anmelden()
        {
            liste.AllowDrop = true;
            liste.PreviewMouseLeftButtonDown += BeiMausGedrueckt;
            liste.PreviewMouseMove += BeiMausBewegt;
            liste.DragOver += BeiZiehenUeber;
            liste.DragLeave += BeiZiehenVerlassen;
            liste.Drop += BeiAblegen;
        }

        public void Abmelden()
        {
            liste.PreviewMouseLeftButtonDown -= BeiMausGedrueckt;
            liste.PreviewMouseMove -= BeiMausBewegt;
            liste.DragOver -= BeiZiehenUeber;
            liste.DragLeave -= BeiZiehenVerlassen;
            liste.Drop -= BeiAblegen;
            ZielSetzen(null, AblageZone.Keine);
        }

        private void BeiMausGedrueckt(object sender, MouseButtonEventArgs e)
        {
            var element = e.OriginalSource as DependencyObject;

            // Knöpfe im Eintrag (z. B. Schließen) starten kein Ziehen.
            _gezogen = Vorfahr<ButtonBase>(element) is null ? EintragUnter(element)?.DataContext : null;
            _startpunkt = e.GetPosition(liste);
        }

        private void BeiMausBewegt(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _gezogen is null)
                return;

            var abstand = e.GetPosition(liste) - _startpunkt;
            if (Math.Abs(abstand.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(abstand.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            var gezogen = _gezogen;
            _gezogen = null;
            DragDrop.DoDragDrop(liste, new DataObject(Datenformat, new Paket(liste, gezogen)), DragDropEffects.Move);
            ZielSetzen(null, AblageZone.Keine);
        }

        private void BeiZiehenUeber(object sender, DragEventArgs e)
        {
            var (_, eintrag, zone) = Auswerten(e);
            ZielSetzen(eintrag, zone);
            e.Effects = zone == AblageZone.Keine ? DragDropEffects.None : DragDropEffects.Move;
            e.Handled = true;
        }

        private void BeiZiehenVerlassen(object sender, DragEventArgs e) => ZielSetzen(null, AblageZone.Keine);

        private void BeiAblegen(object sender, DragEventArgs e)
        {
            var (quelle, eintrag, zone) = Auswerten(e);
            ZielSetzen(null, AblageZone.Keine);
            e.Handled = true;
            if (quelle is null || eintrag?.DataContext is not { } ziel || zone == AblageZone.Keine)
                return;

            var ablage = new Ablage(quelle, ziel, zone);
            if (GetBefehl(liste) is { } befehl && befehl.CanExecute(ablage))
                befehl.Execute(ablage);
        }

        private (object? Quelle, FrameworkElement? Eintrag, AblageZone Zone) Auswerten(DragEventArgs e)
        {
            if (e.Data.GetData(Datenformat) is not Paket { } paket || paket.Liste != liste)
                return (null, null, AblageZone.Keine);

            var eintrag = EintragUnter(e.OriginalSource as DependencyObject);
            if (eintrag is null || ReferenceEquals(eintrag.DataContext, paket.Daten))
                return (paket.Daten, null, AblageZone.Keine);

            var waagerecht = GetAchse(liste) == Orientation.Horizontal;
            var position = e.GetPosition(eintrag);
            var zone = ZoneBestimmen(
                waagerecht ? position.X : position.Y,
                waagerecht ? eintrag.ActualWidth : eintrag.ActualHeight,
                GetZusammenziehenErlaubt(liste));
            return (paket.Daten, eintrag, zone);
        }

        private void ZielSetzen(FrameworkElement? eintrag, AblageZone zone)
        {
            if (_zielEintrag is not null && _zielEintrag != eintrag)
                SetZone(_zielEintrag, AblageZone.Keine);
            _zielEintrag = eintrag;
            if (eintrag is not null)
                SetZone(eintrag, zone);
        }

        private FrameworkElement? EintragUnter(DependencyObject? element)
        {
            while (element is not null && element != liste)
            {
                if (element is FrameworkElement kandidat && liste.ItemContainerGenerator.ItemFromContainer(kandidat) != DependencyProperty.UnsetValue)
                    return kandidat;
                element = Elternteil(element);
            }

            return null;
        }

        private static T? Vorfahr<T>(DependencyObject? element)
            where T : DependencyObject
        {
            while (element is not null and not T)
                element = Elternteil(element);
            return element as T;
        }

        private static DependencyObject? Elternteil(DependencyObject element) =>
            element is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
    }
}
