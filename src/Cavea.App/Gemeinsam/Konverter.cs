using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Cavea.App.Gemeinsam;

/// <summary>
/// Wandelt Werte in <see cref="Visibility"/>: true, nicht-null, nicht-leerer Text und nicht-leere Liste sind
/// sichtbar. <see cref="Umkehren"/> dreht das um; <see cref="Verbergen"/> nutzt Hidden statt Collapsed.
/// </summary>
public sealed class SichtbarKonverter : IValueConverter
{
    /// <summary>Gibt an, ob der Wahrheitswert umgekehrt wird.</summary>
    public bool Umkehren { get; set; }

    /// <summary>Gibt an, ob unsichtbare Elemente ihren Layoutplatz behalten.</summary>
    public bool Verbergen { get; set; }

    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var wahr = value switch
        {
            null => false,
            bool b => b,
            string s => s.Length > 0,
            int i => i != 0,
            ICollection c => c.Count > 0,
            _ => true,
        };

        if (Umkehren)
            wahr = !wahr;
        return wahr ? Visibility.Visible : Verbergen ? Visibility.Hidden : Visibility.Collapsed;
    }

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("Nur Anzeige.");
}

/// <summary>Kehrt einen Wahrheitswert um.</summary>
public sealed class NichtKonverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>Farbe in einen eingefrorenen Pinsel; je Farbe nur ein Pinsel.</summary>
public sealed class FarbePinselKonverter : IValueConverter
{
    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Color farbe ? Pinsel.Fuer(farbe) : DependencyProperty.UnsetValue;

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("Nur Anzeige.");
}

/// <summary>Ob eine Zahl kleiner als der Parameter ist, z. B. für kompakte Bedienleisten bei schmalen Kacheln.</summary>
public sealed class KleinerAlsKonverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var grenze = System.Convert.ToDouble(parameter, CultureInfo.InvariantCulture);
        return value is double zahl && zahl > 0 && zahl < grenze;
    }

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("Nur Anzeige.");
}

/// <summary>Vergleicht einen Wert mit dem Parameter, etwa für Menüs mit Häkchen.</summary>
public sealed class GleichKonverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Equals(value, parameter);

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("Nur Anzeige.");
}

/// <summary>Gemeinsame, eingefrorene Pinsel je Farbe (UI-Thread).</summary>
public static class Pinsel
{
    private static readonly Dictionary<Color, SolidColorBrush> Zwischenspeicher = [];

    /// <summary>Liefert einen eingefrorenen Pinsel für die Farbe.</summary>
    public static SolidColorBrush Fuer(Color farbe)
    {
        if (!Zwischenspeicher.TryGetValue(farbe, out var pinsel))
        {
            pinsel = new SolidColorBrush(farbe);
            pinsel.Freeze();
            if (Zwischenspeicher.Count > 4096)
                Zwischenspeicher.Clear();
            Zwischenspeicher[farbe] = pinsel;
        }

        return pinsel;
    }
}
