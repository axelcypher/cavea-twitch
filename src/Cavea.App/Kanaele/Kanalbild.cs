using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Cavea.App.Bilder;

namespace Cavea.App.Kanaele;

/// <summary>
/// Rundes Kanalbild der Seitenleiste: das Profilbild aus dem <see cref="BildEintrag"/>, kreisförmig beschnitten und
/// ausfüllend; solange es fehlt (Adresse unbekannt, lädt noch, Fehler), der Anfangsbuchstabe auf einem Kreis.
/// </summary>
/// <remarks>
/// Die Größe kommt aus <see cref="FrameworkElement.Width"/> und <see cref="FrameworkElement.Height"/>. Wie
/// <see cref="BildElement"/> abonniert es den Eintrag nur, solange es geladen ist.
/// </remarks>
public sealed class Kanalbild : FrameworkElement
{
    /// <summary>Anzuzeigendes Profilbild; null zeigt den Anfangsbuchstaben.</summary>
    public static readonly DependencyProperty EintragProperty = DependencyProperty.Register(
        nameof(Eintrag), typeof(BildEintrag), typeof(Kanalbild),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, BeiEintragGeaendert));

    /// <summary>Ersatz ohne Bild, in der Regel der Anfangsbuchstabe des Kanals.</summary>
    public static readonly DependencyProperty KuerzelProperty = DependencyProperty.Register(
        nameof(Kuerzel), typeof(string), typeof(Kanalbild),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Füllung des Kreises hinter dem Kürzel.</summary>
    public static readonly DependencyProperty HintergrundProperty = DependencyProperty.Register(
        nameof(Hintergrund), typeof(Brush), typeof(Kanalbild),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Farbe des Kürzels.</summary>
    public static readonly DependencyProperty VordergrundProperty = DependencyProperty.Register(
        nameof(Vordergrund), typeof(Brush), typeof(Kanalbild),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    private IDisposable? _abo;

    /// <summary>Erzeugt das Element.</summary>
    public Kanalbild()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Loaded += (_, _) => Abonnieren();
        Unloaded += (_, _) => Abbestellen();
    }

    /// <summary>Anzuzeigendes Profilbild.</summary>
    public BildEintrag? Eintrag
    {
        get => (BildEintrag?)GetValue(EintragProperty);
        set => SetValue(EintragProperty, value);
    }

    /// <summary>Ersatztext ohne Bild.</summary>
    public string? Kuerzel
    {
        get => (string?)GetValue(KuerzelProperty);
        set => SetValue(KuerzelProperty, value);
    }

    /// <summary>Füllung des Kreises ohne Bild.</summary>
    public Brush? Hintergrund
    {
        get => (Brush?)GetValue(HintergrundProperty);
        set => SetValue(HintergrundProperty, value);
    }

    /// <summary>Farbe des Kürzels.</summary>
    public Brush Vordergrund
    {
        get => (Brush)GetValue(VordergrundProperty);
        set => SetValue(VordergrundProperty, value);
    }

    /// <summary>Ob das Profilbild zu sehen ist (sonst das Kürzel).</summary>
    public bool ZeigtBild => Eintrag?.Bild is not null;

    /// <summary>
    /// Ausschnitt, in den ein Bild der Größe <paramref name="bildBreite"/> × <paramref name="bildHoehe"/> gezeichnet
    /// wird, damit es <paramref name="ziel"/> ohne Verzerrung ganz füllt (mittig, überstehende Ränder fallen weg).
    /// </summary>
    internal static Rect Fuellen(Size ziel, double bildBreite, double bildHoehe)
    {
        if (bildBreite <= 0 || bildHoehe <= 0 || ziel.Width <= 0 || ziel.Height <= 0)
            return new Rect(ziel);

        var faktor = Math.Max(ziel.Width / bildBreite, ziel.Height / bildHoehe);
        var breite = bildBreite * faktor;
        var hoehe = bildHoehe * faktor;
        return new Rect((ziel.Width - breite) / 2, (ziel.Height - hoehe) / 2, breite, hoehe);
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext drawingContext)
    {
        var groesse = RenderSize;
        if (groesse.Width <= 0 || groesse.Height <= 0)
            return;

        var kreis = new EllipseGeometry(new Rect(groesse));
        if (Eintrag is { Bild: { } bild } eintrag)
        {
            drawingContext.PushClip(kreis);
            drawingContext.DrawImage(bild, Fuellen(groesse, eintrag.PixelBreite, eintrag.PixelHoehe));
            drawingContext.Pop();
            return;
        }

        drawingContext.DrawGeometry(Hintergrund, null, kreis);
        if (string.IsNullOrEmpty(Kuerzel))
            return;

        var text = new FormattedText(
            Kuerzel,
            CultureInfo.CurrentUICulture,
            FlowDirection,
            new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            Math.Round(groesse.Height * 0.45),
            Vordergrund,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawingContext.DrawText(text, new Point((groesse.Width - text.Width) / 2, (groesse.Height - text.Height) / 2));
    }

    private static void BeiEintragGeaendert(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var element = (Kanalbild)d;
        if (element.IsLoaded)
        {
            element.Abbestellen();
            element.Abonnieren();
        }
    }

    private void Abonnieren()
    {
        if (_abo is null && Eintrag is { } eintrag)
            _abo = eintrag.Abonnieren(BeiBildGeaendert);
    }

    private void Abbestellen()
    {
        _abo?.Dispose();
        _abo = null;
    }

    private void BeiBildGeaendert(object? sender, EventArgs e) => InvalidateVisual();
}
