using System.Collections.Frozen;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Cavea.App.Themen;

/// <summary>
/// Zeichnet ein Liniensymbol aus <see cref="Symbole"/>: Pfad im 24er-Raster, auf <see cref="GroesseProperty"/> skaliert,
/// Strich 1,75 mit runden Enden in der Schriftfarbe (<see cref="Foreground"/>, geerbt wie bei Text).
/// </summary>
/// <remarks>
/// Einzeln: <c>&lt;t:SymbolBild Daten="{x:Static t:Symbole.Warnung}" /&gt;</c>. Die Größe erbt das Bild von
/// <c>t:SymbolBild.Groesse</c> eines Vorfahren (Standard 16); Stile setzen sie am Knopf. Vor dem Text eines Knopfs:
/// <c>t:SymbolBild.Vorne="{x:Static t:Symbole.X}"</c> (Vorlage des Knopfstils).
/// </remarks>
public sealed class SymbolBild : FrameworkElement
{
    /// <summary>Strichstärke im 24er-Raster, wie im Designsystem.</summary>
    public const double Strichstaerke = 1.75;

    /// <summary>Kantenlänge des Rasters, in dem die Pfade aus <see cref="Symbole"/> liegen.</summary>
    public const double Raster = 24;

    /// <summary>Pfaddaten des Symbols, in der Regel eine Konstante aus <see cref="Symbole"/>.</summary>
    public static readonly DependencyProperty DatenProperty = DependencyProperty.Register(
        nameof(Daten), typeof(string), typeof(SymbolBild),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Kantenlänge in geräteunabhängigen Pixeln; geerbt, damit ein Stil sie am Knopf setzen kann.</summary>
    public static readonly DependencyProperty GroesseProperty = DependencyProperty.RegisterAttached(
        "Groesse", typeof(double), typeof(SymbolBild),
        new FrameworkPropertyMetadata(16d, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Strichstärke im 24er-Raster; Standard <see cref="Strichstaerke"/>, kräftiger etwa für den Haken im Kästchen.</summary>
    public static readonly DependencyProperty StrichProperty = DependencyProperty.Register(
        nameof(Strich), typeof(double), typeof(SymbolBild),
        new FrameworkPropertyMetadata(Strichstaerke, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Symbol vor dem Text eines Knopfs (Pfaddaten aus <see cref="Symbole"/>); null heißt keins.</summary>
    public static readonly DependencyProperty VorneProperty = DependencyProperty.RegisterAttached(
        "Vorne", typeof(string), typeof(SymbolBild), new FrameworkPropertyMetadata(null));

    /// <summary>Strichfarbe; folgt wie bei Text der Schriftfarbe des umgebenden Elements.</summary>
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(SymbolBild),
        new FrameworkPropertyMetadata(SystemColors.ControlTextBrush, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Lazy<FrozenSet<string>> Bekannte = new(() =>
        typeof(Symbole).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToFrozenSet(StringComparer.Ordinal));

    private static readonly Dictionary<string, Geometry?> Geometrien = new(StringComparer.Ordinal);

    static SymbolBild()
    {
        // Rein dekorativ: Bedeutung tragen Knopf und AutomationProperties.Name.
        IsHitTestVisibleProperty.OverrideMetadata(typeof(SymbolBild), new UIPropertyMetadata(false));
        SnapsToDevicePixelsProperty.OverrideMetadata(typeof(SymbolBild), new FrameworkPropertyMetadata(true));
    }

    public string? Daten
    {
        get => (string?)GetValue(DatenProperty);
        set => SetValue(DatenProperty, value);
    }

    public double Strich
    {
        get => (double)GetValue(StrichProperty);
        set => SetValue(StrichProperty, value);
    }

    public Brush? Foreground
    {
        get => (Brush?)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public static double GetGroesse(DependencyObject element) => (double)element.GetValue(GroesseProperty);

    public static void SetGroesse(DependencyObject element, double wert) => element.SetValue(GroesseProperty, wert);

    public static string? GetVorne(DependencyObject element) => (string?)element.GetValue(VorneProperty);

    public static void SetVorne(DependencyObject element, string? wert) => element.SetValue(VorneProperty, wert);

    /// <summary>Ob <paramref name="inhalt"/> eines der Symbole aus <see cref="Symbole"/> ist.</summary>
    public static bool IstSymbol(object? inhalt) => inhalt is string text && Bekannte.Value.Contains(text);

    /// <summary>Geometrie zu Pfaddaten, eingefroren und zwischengespeichert; null, wenn sie sich nicht lesen lassen.</summary>
    public static Geometry? Geometrie(string? daten)
    {
        if (string.IsNullOrWhiteSpace(daten))
            return null;
        lock (Geometrien)
        {
            if (Geometrien.TryGetValue(daten, out var vorhanden))
                return vorhanden;

            Geometry? geometrie;
            try
            {
                geometrie = Geometry.Parse(daten);
                geometrie.Freeze();
            }
            catch (FormatException)
            {
                geometrie = null;
            }

            Geometrien[daten] = geometrie;
            return geometrie;
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        var groesse = GetGroesse(this);
        return new Size(groesse, groesse);
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (Geometrie(Daten) is not { } geometrie || Foreground is not { } pinsel)
            return;

        var groesse = GetGroesse(this);
        var faktor = groesse / Raster;
        var stift = new Pen(pinsel, Strich)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };

        // Mittig im zugeteilten Platz, falls das Layout mehr als die Kantenlänge gibt.
        var x = Math.Max(0, (RenderSize.Width - groesse) / 2);
        var y = Math.Max(0, (RenderSize.Height - groesse) / 2);
        drawingContext.PushTransform(new MatrixTransform(faktor, 0, 0, faktor, x, y));
        drawingContext.DrawGeometry(null, stift, geometrie);
        drawingContext.Pop();
    }
}

/// <summary>
/// Wählt für Inhalte aus <see cref="Symbole"/> die Symbolvorlage (ein <see cref="SymbolBild"/>); alles andere zeigt der
/// <see cref="ContentPresenter"/> wie gewohnt als Text oder Element.
/// </summary>
public sealed class SymbolVorlagenWahl : DataTemplateSelector
{
    /// <summary>Vorlage für Symbole, in <c>Stile.xaml</c> als <c>Symbol.Vorlage</c> gesetzt.</summary>
    public DataTemplate? Vorlage { get; set; }

    /// <inheritdoc />
    public override DataTemplate? SelectTemplate(object item, DependencyObject container) =>
        SymbolBild.IstSymbol(item) ? Vorlage : null;
}
