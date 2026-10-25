using System.Windows;

namespace Cavea.App.Gemeinsam;

/// <summary>Wo ein gezogener Tab landen würde.</summary>
public enum AblageZone
{
    Keine,

    /// <summary>Vor dem Tab einfügen.</summary>
    Davor,

    /// <summary>Auf den Tab ziehen: Multiview.</summary>
    Darauf,

    /// <summary>Hinter dem Tab einfügen.</summary>
    Dahinter,
}

/// <summary>Rückmeldung während Drag &amp; Drop in Tab-Leisten und Listen; das Template zeigt die Zone an.</summary>
public static class TabZiehen
{
    /// <summary>Abhängigkeitseigenschaft für die Ablagezone gezogener Tabs.</summary>
    public static readonly DependencyProperty ZoneProperty = DependencyProperty.RegisterAttached(
        "Zone", typeof(AblageZone), typeof(TabZiehen), new PropertyMetadata(AblageZone.Keine));

    /// <summary>Liest die Ablagezone für gezogene Tabs.</summary>
    public static AblageZone GetZone(DependencyObject element) => (AblageZone)element.GetValue(ZoneProperty);

    /// <summary>Setzt die Ablagezone für gezogene Tabs.</summary>
    public static void SetZone(DependencyObject element, AblageZone wert) => element.SetValue(ZoneProperty, wert);

    /// <summary>
    /// Ermittelt die Zone aus der Mausposition: äußere Viertel fügen davor bzw. dahinter ein, die Mitte zieht zusammen.
    /// Ohne <paramref name="zusammenziehenErlaubt"/> gibt es nur davor und dahinter (Listen).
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
}
