using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Cavea.App.Themen;

namespace Cavea.App.Bilder;

/// <summary>
/// Zeigt einen <see cref="BildEintrag"/> an, auch animiert. Abonniert den Eintrag nur, solange das Element
/// geladen ist; so laufen nur sichtbare Animationen und virtualisierte Listen geben ihre Bilder frei.
/// </summary>
public sealed class BildElement : FrameworkElement
{
    /// <summary>Anzuzeigender Eintrag.</summary>
    public static readonly DependencyProperty EintragProperty = DependencyProperty.Register(
        nameof(Eintrag), typeof(BildEintrag), typeof(BildElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, BeiEintragGeaendert));

    /// <summary>Feste Höhe in geräteunabhängigen Pixeln; die Breite folgt dem Seitenverhältnis. NaN = natürliche Größe.</summary>
    public static readonly DependencyProperty HoeheProperty = DependencyProperty.Register(
        nameof(Hoehe), typeof(double), typeof(BildElement),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Höchste Höhe bei natürlicher Größe.</summary>
    public static readonly DependencyProperty MaxBildHoeheProperty = DependencyProperty.Register(
        nameof(MaxBildHoehe), typeof(double), typeof(BildElement),
        new FrameworkPropertyMetadata(double.PositiveInfinity, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Bildpixel je geräteunabhängigem Pixel; 2 für 2x-Bilder, die in 1x-Größe erscheinen sollen.</summary>
    public static readonly DependencyProperty SkalierungProperty = DependencyProperty.Register(
        nameof(Skalierung), typeof(double), typeof(BildElement),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Text, der erscheint, wenn das Bild nicht geladen werden konnte.</summary>
    public static readonly DependencyProperty ErsatztextProperty = DependencyProperty.Register(
        nameof(Ersatztext), typeof(string), typeof(BildElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Farbe des Ersatztexts.</summary>
    public static readonly DependencyProperty VordergrundProperty = DependencyProperty.Register(
        nameof(Vordergrund), typeof(Brush), typeof(BildElement),
        new FrameworkPropertyMetadata(ErsatztextPinsel(), FrameworkPropertyMetadataOptions.AffectsRender));

    private static SolidColorBrush ErsatztextPinsel()
    {
        var pinsel = new SolidColorBrush(Farbpalette.TextSchwach);
        pinsel.Freeze();
        return pinsel;
    }

    private IDisposable? _abo;
    private Size _letzteGroesse;

    /// <summary>Erzeugt das Element.</summary>
    public BildElement()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Loaded += (_, _) => Abonnieren();
        Unloaded += (_, _) => Abbestellen();
    }

    /// <summary>Bildeintrag für die Darstellung.</summary>
    public BildEintrag? Eintrag
    {
        get => (BildEintrag?)GetValue(EintragProperty);
        set => SetValue(EintragProperty, value);
    }

    /// <summary>Gewünschte Höhe der Bilddarstellung.</summary>
    public double Hoehe
    {
        get => (double)GetValue(HoeheProperty);
        set => SetValue(HoeheProperty, value);
    }

    /// <summary>Maximale Höhe der Bilddarstellung.</summary>
    public double MaxBildHoehe
    {
        get => (double)GetValue(MaxBildHoeheProperty);
        set => SetValue(MaxBildHoeheProperty, value);
    }

    /// <summary>Skalierungsfaktor der Bilddarstellung.</summary>
    public double Skalierung
    {
        get => (double)GetValue(SkalierungProperty);
        set => SetValue(SkalierungProperty, value);
    }

    /// <summary>Text bei fehlendem Bild.</summary>
    public string? Ersatztext
    {
        get => (string?)GetValue(ErsatztextProperty);
        set => SetValue(ErsatztextProperty, value);
    }

    /// <summary>Pinsel für den Ersatztext.</summary>
    public Brush Vordergrund
    {
        get => (Brush)GetValue(VordergrundProperty);
        set => SetValue(VordergrundProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        var eintrag = Eintrag;
        if (eintrag?.Zustand == BildZustand.Fehlgeschlagen && !string.IsNullOrEmpty(Ersatztext))
        {
            var text = Ersatz(Ersatztext);
            return new Size(text.WidthIncludingTrailingWhitespace, text.Height);
        }

        var skalierung = Skalierung > 0 ? Skalierung : 1;
        if (eintrag is { PixelBreite: > 0, PixelHoehe: > 0 })
        {
            var breite = eintrag.PixelBreite / skalierung;
            var hoehe = eintrag.PixelHoehe / skalierung;
            var zielHoehe = double.IsNaN(Hoehe) ? Math.Min(hoehe, MaxBildHoehe) : Hoehe;
            return new Size(breite * zielHoehe / hoehe, zielHoehe);
        }

        // Leere Fläche in Zielgröße, damit Zeilen beim Nachladen nicht springen.
        var platz = double.IsNaN(Hoehe) ? 0 : Hoehe;
        return new Size(platz, platz);
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext drawingContext)
    {
        var eintrag = Eintrag;
        if (eintrag?.Bild is { } bild)
        {
            drawingContext.DrawImage(bild, new Rect(RenderSize));
            return;
        }

        if (eintrag?.Zustand == BildZustand.Fehlgeschlagen && !string.IsNullOrEmpty(Ersatztext))
            drawingContext.DrawText(Ersatz(Ersatztext), new Point(0, 0));
    }

    private static void BeiEintragGeaendert(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var element = (BildElement)d;
        if (element.IsLoaded)
        {
            element.Abbestellen();
            element.Abonnieren();
        }
    }

    private FormattedText Ersatz(string text) => new(
        text,
        CultureInfo.CurrentUICulture,
        FlowDirection,
        new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        TextElement.GetFontSize(this),
        Vordergrund,
        VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private void Abonnieren()
    {
        if (_abo is not null || Eintrag is not { } eintrag)
            return;
        _abo = eintrag.Abonnieren(BeiBildGeaendert);
        _letzteGroesse = new Size(eintrag.PixelBreite, eintrag.PixelHoehe);
    }

    private void Abbestellen()
    {
        _abo?.Dispose();
        _abo = null;
    }

    private void BeiBildGeaendert(object? sender, EventArgs e)
    {
        if (sender is not BildEintrag eintrag)
            return;

        var groesse = new Size(eintrag.PixelBreite, eintrag.PixelHoehe);
        if (groesse != _letzteGroesse || eintrag.Zustand == BildZustand.Fehlgeschlagen)
        {
            _letzteGroesse = groesse;
            InvalidateMeasure();
        }

        InvalidateVisual();
    }
}
