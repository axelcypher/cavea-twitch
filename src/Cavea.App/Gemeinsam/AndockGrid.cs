using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Cavea.Core.Einstellungen;

namespace Cavea.App.Gemeinsam;

/// <summary>
/// Ordnet zwei Kinder an: das erste füllt die Fläche, das zweite (der Chat-Bereich) dockt an der gewählten
/// Seite an, mit GridSplitter dazwischen. Die Größe wird nach dem Ziehen zurückgeschrieben.
/// </summary>
public sealed class AndockGrid : Grid
{
    /// <summary>Abhängigkeitseigenschaft für die Andockseite des Chat-Bereichs.</summary>
    public static readonly DependencyProperty SeiteProperty = DependencyProperty.Register(
        nameof(Seite), typeof(Andockseite), typeof(AndockGrid), new PropertyMetadata(Andockseite.Rechts, BeiAenderung));

    /// <summary>Breite bzw. Höhe des angedockten Teils; nach dem Ziehen zurückgeschrieben.</summary>
    public static readonly DependencyProperty SeitenGroesseProperty = DependencyProperty.Register(
        nameof(SeitenGroesse), typeof(double), typeof(AndockGrid),
        new FrameworkPropertyMetadata(340d, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, BeiAenderung));

    /// <summary>Abhängigkeitseigenschaft für die Sichtbarkeit des Chat-Bereichs.</summary>
    public static readonly DependencyProperty SeiteSichtbarProperty = DependencyProperty.Register(
        nameof(SeiteSichtbar), typeof(bool), typeof(AndockGrid), new PropertyMetadata(true, BeiAenderung));

    /// <summary>Abhängigkeitseigenschaft für die Mindestgröße des Chat-Bereichs.</summary>
    public static readonly DependencyProperty MindestGroesseProperty = DependencyProperty.Register(
        nameof(MindestGroesse), typeof(double), typeof(AndockGrid), new PropertyMetadata(220d, BeiAenderung));

    private readonly GridSplitter _trenner;
    private bool _ziehtGerade;

    /// <summary>Erzeugt das Layout mit Größenregler für den Chat-Bereich.</summary>
    public AndockGrid()
    {
        _trenner = new GridSplitter
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            ShowsPreview = false,
            Focusable = true,
            KeyboardIncrement = 20,
        };
        AutomationProperties.SetName(_trenner, "Größe des Chat-Bereichs ändern");
        _trenner.SetResourceReference(BackgroundProperty, "Rand");
        _trenner.DragStarted += (_, _) => _ziehtGerade = true;
        _trenner.DragCompleted += (_, _) =>
        {
            _ziehtGerade = false;
            GroesseZurueckschreiben();
        };
        _trenner.KeyUp += (_, _) => GroesseZurueckschreiben();
    }

    /// <summary>Andockseite des Chat-Bereichs.</summary>
    public Andockseite Seite
    {
        get => (Andockseite)GetValue(SeiteProperty);
        set => SetValue(SeiteProperty, value);
    }

    /// <summary>Breite oder Höhe des angedockten Chat-Bereichs.</summary>
    public double SeitenGroesse
    {
        get => (double)GetValue(SeitenGroesseProperty);
        set => SetValue(SeitenGroesseProperty, value);
    }

    /// <summary>Gibt an, ob der angedockte Chat-Bereich sichtbar ist.</summary>
    public bool SeiteSichtbar
    {
        get => (bool)GetValue(SeiteSichtbarProperty);
        set => SetValue(SeiteSichtbarProperty, value);
    }

    /// <summary>Mindestgröße des angedockten Chat-Bereichs.</summary>
    public double MindestGroesse
    {
        get => (double)GetValue(MindestGroesseProperty);
        set => SetValue(MindestGroesseProperty, value);
    }

    /// <inheritdoc />
    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        Children.Add(_trenner);
        Anordnen();
    }

    private static void BeiAenderung(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var grid = (AndockGrid)d;
        if (grid.IsInitialized && !grid._ziehtGerade)
            grid.Anordnen();
    }

    private (UIElement? Haupt, UIElement? Seite) Kinder()
    {
        UIElement? haupt = null;
        UIElement? seite = null;
        foreach (UIElement kind in Children)
        {
            if (kind == _trenner)
                continue;
            if (haupt is null)
                haupt = kind;
            else
                seite ??= kind;
        }

        return (haupt, seite);
    }

    private void Anordnen()
    {
        var (haupt, seite) = Kinder();
        RowDefinitions.Clear();
        ColumnDefinitions.Clear();
        if (haupt is null)
            return;

        foreach (var kind in new[] { haupt, seite, _trenner })
        {
            if (kind is null)
                continue;
            SetRow(kind, 0);
            SetColumn(kind, 0);
        }

        var sichtbar = SeiteSichtbar && seite is not null;
        if (seite is not null)
            seite.Visibility = sichtbar ? Visibility.Visible : Visibility.Collapsed;
        _trenner.Visibility = sichtbar ? Visibility.Visible : Visibility.Collapsed;
        if (!sichtbar)
            return;

        var groesse = Math.Max(MindestGroesse, SeitenGroesse);
        var waagerecht = Seite is Andockseite.Links or Andockseite.Rechts;
        var seiteZuerst = Seite is Andockseite.Links or Andockseite.Oben;
        _trenner.ResizeDirection = waagerecht ? GridResizeDirection.Columns : GridResizeDirection.Rows;
        _trenner.Width = waagerecht ? 4 : double.NaN;
        _trenner.Height = waagerecht ? double.NaN : 4;
        _trenner.Cursor = waagerecht ? System.Windows.Input.Cursors.SizeWE : System.Windows.Input.Cursors.SizeNS;

        var seitenTeil = new GridLength(groesse, GridUnitType.Pixel);
        var stern = new GridLength(1, GridUnitType.Star);
        var trennTeil = GridLength.Auto;
        var teile = seiteZuerst ? new[] { seitenTeil, trennTeil, stern } : [stern, trennTeil, seitenTeil];
        for (var i = 0; i < teile.Length; i++)
        {
            var minimum = teile[i].IsAuto ? 0 : MindestGroesse;
            if (waagerecht)
                ColumnDefinitions.Add(new ColumnDefinition { Width = teile[i], MinWidth = minimum });
            else
                RowDefinitions.Add(new RowDefinition { Height = teile[i], MinHeight = minimum });
        }

        var hauptIndex = seiteZuerst ? 2 : 0;
        var seitenIndex = seiteZuerst ? 0 : 2;
        if (waagerecht)
        {
            SetColumn(haupt, hauptIndex);
            SetColumn(seite!, seitenIndex);
            SetColumn(_trenner, 1);
        }
        else
        {
            SetRow(haupt, hauptIndex);
            SetRow(seite!, seitenIndex);
            SetRow(_trenner, 1);
        }
    }

    private void GroesseZurueckschreiben()
    {
        var (_, seite) = Kinder();
        if (seite is null || !SeiteSichtbar)
            return;

        var waagerecht = Seite is Andockseite.Links or Andockseite.Rechts;
        var index = Seite is Andockseite.Links or Andockseite.Oben ? 0 : 2;
        var neu = waagerecht
            ? (ColumnDefinitions.Count > index ? ColumnDefinitions[index].ActualWidth : 0)
            : (RowDefinitions.Count > index ? RowDefinitions[index].ActualHeight : 0);
        if (neu > 0 && Math.Abs(neu - SeitenGroesse) >= 1)
            SetCurrentValue(SeitenGroesseProperty, Math.Round(neu));
    }
}
