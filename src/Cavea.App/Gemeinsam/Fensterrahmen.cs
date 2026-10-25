using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Cavea.App.Themen;

namespace Cavea.App.Gemeinsam;

/// <summary>
/// Fenster ohne Windows-Titelleiste: Die eigene Titelleiste der App liegt im Client-Bereich (WindowChrome). Links,
/// rechts und unten bleibt der native, unsichtbare Rand von Windows, sodass Größe ändern, Schatten und Aero Snap wie
/// gewohnt funktionieren, auch dort, wo das Video (HwndHost) bis an den Rand reicht.
/// </summary>
/// <remarks>
/// <para>
/// Bewusst ohne <c>AllowsTransparency</c>: Das verträgt sich nicht mit dem HwndHost, in dem mpv zeichnet.
/// </para>
/// <para>
/// Unter Windows 11 bekommt das Fenster runde Ecken und einen dunklen Rand, und der eigene Maximieren-Knopf zeigt
/// beim Überfahren das Snap-Layout-Menü. Dafür meldet der Fensterrahmen Windows den Knopf als
/// <c>HTMAXBUTTON</c>; Mauszustände kommen dann als Nicht-Client-Nachrichten und landen in
/// <see cref="SchwebtProperty"/> und <see cref="GedruecktProperty"/>.
/// </para>
/// </remarks>
public sealed partial class Fensterrahmen
{
    /// <summary>Ob die Maus über dem Knopf steht, gemeldet über Nicht-Client-Nachrichten.</summary>
    public static readonly DependencyProperty SchwebtProperty = DependencyProperty.RegisterAttached(
        "Schwebt", typeof(bool), typeof(Fensterrahmen), new PropertyMetadata(false));

    /// <summary>Ob der Knopf gerade gedrückt ist, gemeldet über Nicht-Client-Nachrichten.</summary>
    public static readonly DependencyProperty GedruecktProperty = DependencyProperty.RegisterAttached(
        "Gedrueckt", typeof(bool), typeof(Fensterrahmen), new PropertyMetadata(false));

    /// <summary>Breite des Bereichs zum Ziehen der Größe am oberen Rand, in geräteunabhängigen Pixeln.</summary>
    public const double ObererRand = 6;

    private const int WmNcHitTest = 0x0084;
    private const int WmNcMouseMove = 0x00A0;
    private const int WmNcLButtonDown = 0x00A1;
    private const int WmNcLButtonUp = 0x00A2;
    private const int WmNcMouseLeave = 0x02A2;
    private const int WmMouseMove = 0x0200;
    private const int HtMaxButton = 9;

    private readonly Window _fenster;
    private readonly FrameworkElement _inhalt;
    private readonly Button _maximieren;
    private readonly double _titelleistenHoehe;
    private nint _handle;
    private bool _vollbild;

    /// <param name="fenster">Das Fenster ohne Windows-Titelleiste.</param>
    /// <param name="inhalt">Oberstes Element des Fensters; bekommt bei maximiertem Fenster den Überstand als Rand.</param>
    /// <param name="maximieren">Eigener Maximieren-Knopf, an dem Windows 11 das Snap-Layout-Menü zeigt.</param>
    /// <param name="titelleistenHoehe">Höhe der eigenen Titelleiste; ihr freier Hintergrund zieht das Fenster.</param>
    public Fensterrahmen(Window fenster, FrameworkElement inhalt, Button maximieren, double titelleistenHoehe)
    {
        ArgumentNullException.ThrowIfNull(fenster);
        ArgumentNullException.ThrowIfNull(inhalt);
        ArgumentNullException.ThrowIfNull(maximieren);
        _fenster = fenster;
        _inhalt = inhalt;
        _maximieren = maximieren;
        _titelleistenHoehe = titelleistenHoehe;

        WindowChrome.SetWindowChrome(fenster, NormalerRahmen(titelleistenHoehe));
        fenster.SourceInitialized += BeiQuelleBereit;
        fenster.StateChanged += (_, _) => UeberstandAnwenden();
        fenster.LocationChanged += (_, _) => UeberstandAnwenden();
        fenster.SizeChanged += (_, _) => UeberstandAnwenden();
        fenster.DpiChanged += (_, _) => UeberstandAnwenden();
    }

    public static bool GetSchwebt(DependencyObject element) => (bool)element.GetValue(SchwebtProperty);

    public static void SetSchwebt(DependencyObject element, bool wert) => element.SetValue(SchwebtProperty, wert);

    public static bool GetGedrueckt(DependencyObject element) => (bool)element.GetValue(GedruecktProperty);

    public static void SetGedrueckt(DependencyObject element, bool wert) => element.SetValue(GedruecktProperty, wert);

    /// <summary>Rahmen für den normalen Betrieb: eigene Titelleiste oben, native Ränder links, rechts und unten.</summary>
    public static WindowChrome NormalerRahmen(double titelleistenHoehe) => new()
    {
        CaptionHeight = titelleistenHoehe,
        ResizeBorderThickness = new Thickness(ObererRand),
        // Ein Pixel DWM-Glas: Damit zeichnet Windows die nativen Ränder unsichtbar (mit Schatten) statt klassisch weiß.
        GlassFrameThickness = new Thickness(0, 0, 0, 1),
        CornerRadius = new CornerRadius(0),
        UseAeroCaptionButtons = false,
        NonClientFrameEdges = NonClientFrameEdges.Left | NonClientFrameEdges.Right | NonClientFrameEdges.Bottom,
    };

    /// <summary>Rahmen im Vollbild: kein Ziehbereich und keine Ränder, das Video füllt den ganzen Bildschirm.</summary>
    public static WindowChrome VollbildRahmen() => new()
    {
        CaptionHeight = 0,
        ResizeBorderThickness = new Thickness(0),
        GlassFrameThickness = new Thickness(0),
        CornerRadius = new CornerRadius(0),
        UseAeroCaptionButtons = false,
        NonClientFrameEdges = NonClientFrameEdges.None,
    };

    /// <summary>Schaltet zwischen normalem Rahmen und Vollbild um; Fensterstil und -zustand setzt das Fenster selbst.</summary>
    public void Vollbild(bool vollbild)
    {
        if (vollbild == _vollbild)
            return;
        _vollbild = vollbild;
        WindowChrome.SetWindowChrome(_fenster, vollbild ? VollbildRahmen() : NormalerRahmen(_titelleistenHoehe));
        KnopfzustandZuruecksetzen();
        UeberstandAnwenden();
    }

    /// <summary>
    /// Wie weit der Client-Bereich eines maximierten Fensters über den Arbeitsbereich des Bildschirms hinausragt
    /// (in Pixeln), umgerechnet in geräteunabhängige Pixel.
    /// </summary>
    internal static Thickness Ueberstand(Bildschirmrechteck client, Bildschirmrechteck arbeitsbereich, double skalierungX, double skalierungY) =>
        new(
            Math.Max(0, arbeitsbereich.Links - client.Links) / skalierungX,
            Math.Max(0, arbeitsbereich.Oben - client.Oben) / skalierungY,
            Math.Max(0, client.Rechts - arbeitsbereich.Rechts) / skalierungX,
            Math.Max(0, client.Unten - arbeitsbereich.Unten) / skalierungY);

    private void BeiQuelleBereit(object? sender, EventArgs e)
    {
        _handle = new WindowInteropHelper(_fenster).Handle;
        Dwm.Windows11Rahmen(_handle, Farbpalette.Rand);
        HwndSource.FromHwnd(_handle)?.AddHook(Fensterprozedur);
        UeberstandAnwenden();
    }

    /// <summary>
    /// Maximiert ragt ein Fenster mit WindowChrome oben über den Bildschirm hinaus (dort fehlt der native Rand). Der
    /// Inhalt rückt um genau diesen Überstand ein; im Vollbild und im Normalzustand gibt es keinen.
    /// </summary>
    private void UeberstandAnwenden()
    {
        if (_handle == 0)
            return;

        var rand = new Thickness(0);
        if (!_vollbild && _fenster.WindowState == WindowState.Maximized
            && Win32.ClientBereich(_handle) is { } client && Win32.Arbeitsbereich(_handle) is { } arbeitsbereich)
        {
            var dpi = VisualTreeHelper.GetDpi(_fenster);
            rand = Ueberstand(client, arbeitsbereich, dpi.DpiScaleX, dpi.DpiScaleY);
        }

        if (_inhalt.Margin != rand)
            _inhalt.Margin = rand;
    }

    private nint Fensterprozedur(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case WmNcHitTest when !_vollbild && UeberMaximieren(lParam):
                handled = true;
                return HtMaxButton;

            case WmNcMouseMove:
                SetSchwebt(_maximieren, (int)wParam == HtMaxButton);
                break;

            case WmNcLButtonDown when (int)wParam == HtMaxButton:
                // Selbst behandeln, sonst zeichnet Windows einen klassischen Knopf über die Titelleiste.
                SetGedrueckt(_maximieren, true);
                handled = true;
                return 0;

            case WmNcLButtonUp when (int)wParam == HtMaxButton:
                if (GetGedrueckt(_maximieren))
                    MaximierenUmschalten(_fenster);
                SetGedrueckt(_maximieren, false);
                handled = true;
                return 0;

            case WmNcMouseLeave:
            case WmMouseMove:
                KnopfzustandZuruecksetzen();
                break;
        }

        return 0;
    }

    /// <summary>Maximiert das Fenster bzw. stellt es wieder her.</summary>
    public static void MaximierenUmschalten(Window fenster)
    {
        ArgumentNullException.ThrowIfNull(fenster);
        if (fenster.WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(fenster);
        else
            SystemCommands.MaximizeWindow(fenster);
    }

    private void KnopfzustandZuruecksetzen()
    {
        SetSchwebt(_maximieren, false);
        SetGedrueckt(_maximieren, false);
    }

    private bool UeberMaximieren(nint lParam)
    {
        if (!_maximieren.IsVisible || _maximieren.ActualWidth <= 0)
            return false;

        // lParam trägt die Bildschirmkoordinaten als vorzeichenbehaftete 16-Bit-Werte (Mehrschirmbetrieb).
        var punkt = new Point((short)((long)lParam & 0xFFFF), (short)(((long)lParam >> 16) & 0xFFFF));
        var obenLinks = _maximieren.PointToScreen(new Point(0, 0));
        var untenRechts = _maximieren.PointToScreen(new Point(_maximieren.ActualWidth, _maximieren.ActualHeight));
        return new Rect(obenLinks, untenRechts).Contains(punkt);
    }

    /// <summary>Rechteck in Bildschirmpixeln.</summary>
    internal readonly record struct Bildschirmrechteck(int Links, int Oben, int Rechts, int Unten);

    private static partial class Win32
    {
        private const uint MonitorNaechster = 2;

        public static Bildschirmrechteck? ClientBereich(nint hwnd)
        {
            if (!GetClientRect(hwnd, out var rechteck))
                return null;
            var ursprung = new Punkt(0, 0);
            if (!ClientToScreen(hwnd, ref ursprung))
                return null;
            return new Bildschirmrechteck(ursprung.X, ursprung.Y, ursprung.X + rechteck.Rechts, ursprung.Y + rechteck.Unten);
        }

        public static Bildschirmrechteck? Arbeitsbereich(nint hwnd)
        {
            var monitor = MonitorFromWindow(hwnd, MonitorNaechster);
            var info = new Monitorinfo { Groesse = Marshal.SizeOf<Monitorinfo>() };
            if (monitor == 0 || !GetMonitorInfoW(monitor, ref info))
                return null;
            var a = info.Arbeitsbereich;
            return new Bildschirmrechteck(a.Links, a.Oben, a.Rechts, a.Unten);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rechteck
        {
            public int Links;
            public int Oben;
            public int Rechts;
            public int Unten;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Punkt(int x, int y)
        {
            public int X = x;
            public int Y = y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Monitorinfo
        {
            public int Groesse;
            public Rechteck Monitor;
            public Rechteck Arbeitsbereich;
            public uint Flags;
        }

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetClientRect(nint hwnd, out Rechteck rechteck);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool ClientToScreen(nint hwnd, ref Punkt punkt);

        [LibraryImport("user32.dll")]
        private static partial nint MonitorFromWindow(nint hwnd, uint flags);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetMonitorInfoW(nint monitor, ref Monitorinfo info);
    }

    /// <summary>Darstellung des Fensterrahmens durch den Desktop Window Manager (nur Windows 11; ältere ignorieren es).</summary>
    private static partial class Dwm
    {
        private const int DunklerModus = 20;
        private const int EckenVorgabe = 33;
        private const int Randfarbe = 34;
        private const int EckenRund = 2;

        public static void Windows11Rahmen(nint hwnd, Color rand)
        {
            // Rückgabewerte bewusst ignoriert: Unter Windows 10 kennt DWM diese Attribute nicht, das Fenster bleibt eckig.
            var an = 1;
            _ = DwmSetWindowAttribute(hwnd, DunklerModus, ref an, sizeof(int));
            var rund = EckenRund;
            _ = DwmSetWindowAttribute(hwnd, EckenVorgabe, ref rund, sizeof(int));
            var farbe = rand.R | (rand.G << 8) | (rand.B << 16);
            _ = DwmSetWindowAttribute(hwnd, Randfarbe, ref farbe, sizeof(int));
        }

        [LibraryImport("dwmapi.dll")]
        private static partial int DwmSetWindowAttribute(nint hwnd, int attribut, ref int wert, int groesse);
    }
}
