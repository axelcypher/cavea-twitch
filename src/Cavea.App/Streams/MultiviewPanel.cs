using System.Windows;
using System.Windows.Controls;
using Cavea.Core.Einstellungen;

namespace Cavea.App.Streams;

/// <summary>Ordnet Kacheln im Fokus- oder Raster-Layout an (siehe <see cref="MultiviewAnordnung"/>).</summary>
public sealed class MultiviewPanel : Panel
{
    public static readonly DependencyProperty LayoutProperty = DependencyProperty.Register(
        nameof(Layout), typeof(MultiviewLayout), typeof(MultiviewPanel),
        new FrameworkPropertyMetadata(MultiviewLayout.Fokus, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty AbstandProperty = DependencyProperty.Register(
        nameof(Abstand), typeof(double), typeof(MultiviewPanel),
        new FrameworkPropertyMetadata(4d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty LeistenHoeheProperty = DependencyProperty.Register(
        nameof(LeistenHoehe), typeof(double), typeof(MultiviewPanel),
        new FrameworkPropertyMetadata(40d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>Kennzeichnet die große Kachel im Fokus-Layout (am Container der Kachel gesetzt).</summary>
    public static readonly DependencyProperty IstFokusProperty = DependencyProperty.RegisterAttached(
        "IstFokus", typeof(bool), typeof(MultiviewPanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure | FrameworkPropertyMetadataOptions.AffectsParentArrange));

    public MultiviewLayout Layout
    {
        get => (MultiviewLayout)GetValue(LayoutProperty);
        set => SetValue(LayoutProperty, value);
    }

    public double Abstand
    {
        get => (double)GetValue(AbstandProperty);
        set => SetValue(AbstandProperty, value);
    }

    public double LeistenHoehe
    {
        get => (double)GetValue(LeistenHoeheProperty);
        set => SetValue(LeistenHoeheProperty, value);
    }

    public static bool GetIstFokus(DependencyObject element) => (bool)element.GetValue(IstFokusProperty);

    public static void SetIstFokus(DependencyObject element, bool wert) => element.SetValue(IstFokusProperty, wert);

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        var flaeche = new Size(
            double.IsInfinity(availableSize.Width) ? 1280 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 720 : availableSize.Height);
        var rechtecke = Berechnen(flaeche);
        for (var i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Measure(i < rechtecke.Count ? rechtecke[i].Size : default);
        return flaeche;
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        var rechtecke = Berechnen(finalSize);
        for (var i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(i < rechtecke.Count ? rechtecke[i] : default);
        return finalSize;
    }

    private IReadOnlyList<Rect> Berechnen(Size flaeche)
    {
        var fokus = 0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            if (GetIstFokus(InternalChildren[i]))
            {
                fokus = i;
                break;
            }
        }

        return MultiviewAnordnung.Berechnen(Layout, InternalChildren.Count, fokus, flaeche, Abstand, LeistenHoehe);
    }
}
