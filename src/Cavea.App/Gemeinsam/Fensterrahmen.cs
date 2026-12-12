using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
/// <para>
/// Nebenfenster (Dialoge, Flüstern, Kanalpunkte) bekommen denselben Rahmen über <see cref="NebenfensterProperty"/>,
/// das der Stil <c>NebenfensterStil</c> setzt. Ihre Titelleiste kommt aus dessen Vorlage; Inhalt und
/// Maximieren-Knopf findet der Rahmen dort als <c>PART_Inhalt</c> und <c>PART_Maximieren</c>.
/// </para>
/// <para>
/// Glas (Latinum Glas, siehe <c>docs/design.md</c>): Erlaubt <see cref="Glas"/> es, liegt das DWM-Glas über dem ganzen
/// Fenster (<c>GlassFrameThickness = -1</c>) mit Acryl als Systemhintergrund (<c>DWMWA_SYSTEMBACKDROP_TYPE</c>), und
/// <see cref="GlasAktivProperty"/> schaltet die Fensterstile auf den Schleier um. Weil DWM bei ganz ausgedehntem Rahmen
/// die eigenen Fensterknöpfe hinter den Inhalt zeichnet, fehlt dem Fenster dann <c>WS_SYSMENU</c>; Schließen (auch
/// Alt+F4 und über die Taskleiste) und das Systemmenü (Rechtsklick auf die Titelleiste, Alt+Leertaste) übernimmt der
/// Rahmen selbst. Scheitert etwas oder läuft Vollbild, bleibt bzw. wird das Fenster deckend.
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

    /// <summary>Schaltet ein Nebenfenster auf den eigenen Rahmen um; nur vor dem Anzeigen wirksam.</summary>
    public static readonly DependencyProperty NebenfensterProperty = DependencyProperty.RegisterAttached(
        "Nebenfenster", typeof(bool), typeof(Fensterrahmen), new PropertyMetadata(false, BeiNebenfensterGeaendert));

    /// <summary>Ob das Fenster gerade Glas hat; die Fensterstile wählen danach den Hintergrund (Schleier oder deckend).</summary>
    public static readonly DependencyProperty GlasAktivProperty = DependencyProperty.RegisterAttached(
        "GlasAktiv", typeof(bool), typeof(Fensterrahmen), new PropertyMetadata(false));

    /// <summary>Hält den Rahmen eines Nebenfensters so lange wie das Fenster.</summary>
    private static readonly DependencyProperty RahmenProperty = DependencyProperty.RegisterAttached(
        "Rahmen", typeof(Fensterrahmen), typeof(Fensterrahmen), new PropertyMetadata(null));

    /// <summary>Fensterknopf Maximieren bzw. Wiederherstellen der Nebenfenster.</summary>
    public static readonly RoutedCommand MaximierenUmschaltenBefehl = new(nameof(MaximierenUmschaltenBefehl), typeof(Fensterrahmen));

    /// <summary>Breite des Bereichs zum Ziehen der Größe am oberen Rand, in geräteunabhängigen Pixeln.</summary>
    public const double ObererRand = 6;

    /// <summary>Höhe der Titelleiste von Nebenfenstern in geräteunabhängigen Pixeln.</summary>
    public const double NebenfensterTitelleistenHoehe = 36;

    private const int WmNcHitTest = 0x0084;
    private const int WmNcMouseMove = 0x00A0;
    private const int WmNcLButtonDown = 0x00A1;
    private const int WmNcLButtonUp = 0x00A2;
    private const int WmNcMouseLeave = 0x02A2;
    private const int WmMouseMove = 0x0200;
    private const int WmStyleChanging = 0x007C;
    private const int WmSysCommand = 0x0112;
    private const int WmSysKeyDown = 0x0104;
    private const int WmNcRButtonUp = 0x00A5;
    private const int HtCaption = 2;
    private const int HtMaxButton = 9;
    private const int ScClose = 0xF060;
    private const int ScKeyMenu = 0xF100;
    private const int VkF4 = 0x73;

    private readonly Window _fenster;
    private readonly double _titelleistenHoehe;
    private FrameworkElement? _inhalt;
    private Button? _maximieren;
    private nint _handle;
    private bool _vollbild;
    private bool _glas;
    private nint _systemmenue;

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
        Verbinden();
    }

    /// <summary>Rahmen eines Nebenfensters; Inhalt und Maximieren-Knopf kommen später aus der Vorlage.</summary>
    private Fensterrahmen(Window fenster)
    {
        _fenster = fenster;
        _titelleistenHoehe = NebenfensterTitelleistenHoehe;
        Verbinden();

        fenster.Loaded += (_, _) => UeberstandAnwenden();
        fenster.CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) => SystemCommands.MinimizeWindow(fenster)));
        fenster.CommandBindings.Add(new CommandBinding(MaximierenUmschaltenBefehl, (_, _) => MaximierenUmschalten(fenster)));
        fenster.CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => SystemCommands.CloseWindow(fenster)));
    }

    public static bool GetNebenfenster(DependencyObject element) => (bool)element.GetValue(NebenfensterProperty);

    public static void SetNebenfenster(DependencyObject element, bool wert) => element.SetValue(NebenfensterProperty, wert);

    private void Verbinden()
    {
        // Vor dem Anlegen des Fensters entschieden, damit der Rahmen gleich mit Glas entsteht.
        _glas = Glas.Moeglich(Glas.AktuelleLage());
        WindowChrome.SetWindowChrome(_fenster, NormalerRahmen(_titelleistenHoehe, _glas));
        _fenster.SourceInitialized += BeiQuelleBereit;
        _fenster.StateChanged += (_, _) => UeberstandAnwenden();
        _fenster.LocationChanged += (_, _) => UeberstandAnwenden();
        _fenster.SizeChanged += (_, _) => UeberstandAnwenden();
        _fenster.DpiChanged += (_, _) => UeberstandAnwenden();
    }

    private static void BeiNebenfensterGeaendert(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is Window fenster && e.NewValue is true && fenster.GetValue(RahmenProperty) is null)
            fenster.SetValue(RahmenProperty, new Fensterrahmen(fenster));
    }

    public static bool GetSchwebt(DependencyObject element) => (bool)element.GetValue(SchwebtProperty);

    public static void SetSchwebt(DependencyObject element, bool wert) => element.SetValue(SchwebtProperty, wert);

    public static bool GetGedrueckt(DependencyObject element) => (bool)element.GetValue(GedruecktProperty);

    public static void SetGedrueckt(DependencyObject element, bool wert) => element.SetValue(GedruecktProperty, wert);

    public static bool GetGlasAktiv(DependencyObject element) => (bool)element.GetValue(GlasAktivProperty);

    public static void SetGlasAktiv(DependencyObject element, bool wert) => element.SetValue(GlasAktivProperty, wert);

    /// <summary>Rahmen für den normalen Betrieb ohne Glas: eigene Titelleiste oben, native Ränder links, rechts und unten.</summary>
    public static WindowChrome NormalerRahmen(double titelleistenHoehe) => NormalerRahmen(titelleistenHoehe, glas: false);

    /// <summary>Rahmen für den normalen Betrieb; mit Glas liegt das DWM-Glas über dem ganzen Fenster.</summary>
    public static WindowChrome NormalerRahmen(double titelleistenHoehe, bool glas) => new()
    {
        CaptionHeight = titelleistenHoehe,
        ResizeBorderThickness = new Thickness(ObererRand),
        // Ohne Glas ein Pixel DWM-Glas: Damit zeichnet Windows die nativen Ränder unsichtbar (mit Schatten) statt
        // klassisch weiß. Mit Glas das ganze Fenster, damit der Systemhintergrund unter dem Schleier liegt.
        GlassFrameThickness = glas ? WindowChrome.GlassFrameCompleteThickness : new Thickness(0, 0, 0, 1),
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
        WindowChrome.SetWindowChrome(_fenster, vollbild ? VollbildRahmen() : NormalerRahmen(_titelleistenHoehe, _glas));
        if (_glas && _handle != 0)
        {
            // Im Vollbild deckend: kein Systemhintergrund, deckender Fensterhintergrund über GlasAktiv.
            _ = Dwm.Systemhintergrund(_handle, vollbild ? Dwm.HintergrundKeiner : Dwm.HintergrundAcryl);
            SetGlasAktiv(_fenster, !vollbild);
        }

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
        if (_glas)
            GlasEinschalten();
        UeberstandAnwenden();
    }

    /// <summary>
    /// Acryl als Systemhintergrund, Glas über das ganze Fenster und Schleier statt deckendem Hintergrund. Lehnt DWM den
    /// Systemhintergrund ab, bleibt das Fenster deckend wie ohne Glas.
    /// </summary>
    private void GlasEinschalten()
    {
        if (!Dwm.Systemhintergrund(_handle, Dwm.HintergrundAcryl) || !Dwm.GlasAusdehnen(_handle))
        {
            _glas = false;
            _ = Dwm.Systemhintergrund(_handle, Dwm.HintergrundKeiner);
            WindowChrome.SetWindowChrome(_fenster, NormalerRahmen(_titelleistenHoehe, glas: false));
            return;
        }

        // Ohne WS_SYSMENU zeichnet DWM keine nativen Fensterknöpfe hinter den Schleier. Das Systemmenü wird vorher
        // angelegt, damit es für Rechtsklick und Alt+Leertaste erhalten bleibt.
        _systemmenue = Win32.Systemmenue(_handle);
        Win32.SystemmenueStilEntfernen(_handle);
        SetGlasAktiv(_fenster, true);
    }

    /// <summary>
    /// Maximiert ragt ein Fenster mit WindowChrome oben über den Bildschirm hinaus (dort fehlt der native Rand). Der
    /// Inhalt rückt um genau diesen Überstand ein; im Vollbild und im Normalzustand gibt es keinen.
    /// </summary>
    private void UeberstandAnwenden()
    {
        TeileSuchen();
        if (_handle == 0 || _inhalt is null)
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

    /// <summary>Bei Nebenfenstern: Inhalt und Maximieren-Knopf aus der Vorlage, sobald sie angewendet ist.</summary>
    private void TeileSuchen()
    {
        if (_inhalt is not null || _fenster.Template is not { } vorlage)
            return;
        _inhalt = vorlage.FindName("PART_Inhalt", _fenster) as FrameworkElement;
        _maximieren ??= vorlage.FindName("PART_Maximieren", _fenster) as Button;
    }

    private nint Fensterprozedur(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_glas && OhneSystemmenueBehandeln(msg, wParam, lParam))
        {
            handled = true;
            return 0;
        }

        if (_maximieren is not { } maximieren)
            return 0;

        switch (msg)
        {
            case WmNcHitTest when !_vollbild && UeberMaximieren(lParam):
                handled = true;
                return HtMaxButton;

            case WmNcMouseMove:
                SetSchwebt(maximieren, (int)wParam == HtMaxButton);
                break;

            case WmNcLButtonDown when (int)wParam == HtMaxButton:
                // Selbst behandeln, sonst zeichnet Windows einen klassischen Knopf über die Titelleiste.
                SetGedrueckt(maximieren, true);
                handled = true;
                return 0;

            case WmNcLButtonUp when (int)wParam == HtMaxButton:
                if (GetGedrueckt(maximieren))
                    MaximierenUmschalten(_fenster);
                SetGedrueckt(maximieren, false);
                handled = true;
                return 0;

            case WmNcMouseLeave:
            case WmMouseMove:
                KnopfzustandZuruecksetzen();
                break;
        }

        return 0;
    }

    /// <summary>
    /// Was Windows ohne <c>WS_SYSMENU</c> nicht mehr sicher selbst tut: Schließen (Knopf, Alt+F4, Taskleiste) und das
    /// Systemmenü. Hält außerdem den Stil frei von <c>WS_SYSMENU</c>, wenn WPF ihn neu setzt (etwa beim Vollbild).
    /// </summary>
    /// <returns>true, wenn die Nachricht damit erledigt ist.</returns>
    private bool OhneSystemmenueBehandeln(int msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WmStyleChanging when (int)wParam == Win32.GwlStil:
                Win32.SystemmenueAusStilwechsel(lParam);
                return false;

            case WmSysCommand when ((int)wParam & 0xFFF0) == ScClose:
                SchliessenAnstossen();
                return true;

            case WmSysCommand when ((int)wParam & 0xFFF0) == ScKeyMenu && (int)lParam == ' ':
                // Alt+Leertaste: Systemmenü unter dem linken Ende der Titelleiste.
                var ecke = _fenster.PointToScreen(new Point(0, _titelleistenHoehe));
                SystemmenueZeigen((int)ecke.X, (int)ecke.Y);
                return true;

            // Alt+F4 (Bit 29: Alt gedrückt).
            case WmSysKeyDown when (int)wParam == VkF4 && ((long)lParam & (1L << 29)) != 0:
                SchliessenAnstossen();
                return true;

            case WmNcRButtonUp when (int)wParam == HtCaption && !_vollbild:
                SystemmenueZeigen((short)((long)lParam & 0xFFFF), (short)(((long)lParam >> 16) & 0xFFFF));
                return true;

            default:
                return false;
        }
    }

    /// <summary>Schließt wie <c>WM_CLOSE</c> (mit <c>Closing</c>), aber erst nach der laufenden Nachricht.</summary>
    private void SchliessenAnstossen() => _ = _fenster.Dispatcher.InvokeAsync(() =>
    {
        // Zweimal Alt+F4 kurz hintereinander: Das zweite Schließen fände kein Fenster mehr.
        if (PresentationSource.FromVisual(_fenster) is not null)
            _fenster.Close();
    });

    /// <summary>Zeigt das Systemmenü an einem Bildschirmpunkt (Pixel) und führt den gewählten Befehl aus.</summary>
    private void SystemmenueZeigen(int x, int y)
    {
        if (_systemmenue == 0)
            return;

        var groesseAenderbar = _fenster.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        var normal = _fenster.WindowState == WindowState.Normal;
        Win32.Menuepunkt(_systemmenue, Win32.ScRestore, !normal && groesseAenderbar);
        Win32.Menuepunkt(_systemmenue, Win32.ScMove, normal);
        Win32.Menuepunkt(_systemmenue, Win32.ScSize, normal && groesseAenderbar);
        Win32.Menuepunkt(_systemmenue, Win32.ScMinimize, _fenster.ResizeMode != ResizeMode.NoResize && _fenster.ShowInTaskbar);
        Win32.Menuepunkt(_systemmenue, Win32.ScMaximize, normal && groesseAenderbar);
        Win32.Menuepunkt(_systemmenue, ScClose, true);

        var befehl = Win32.MenueZeigen(_systemmenue, x, y, _handle);
        if (befehl != 0)
            Win32.Befehl(_handle, befehl);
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
        if (_maximieren is null)
            return;
        SetSchwebt(_maximieren, false);
        SetGedrueckt(_maximieren, false);
    }

    private bool UeberMaximieren(nint lParam)
    {
        if (_maximieren is null || !_maximieren.IsVisible || _maximieren.ActualWidth <= 0)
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
        public const int GwlStil = -16;
        public const int ScRestore = 0xF120;
        public const int ScMove = 0xF010;
        public const int ScSize = 0xF000;
        public const int ScMinimize = 0xF020;
        public const int ScMaximize = 0xF030;

        private const uint MonitorNaechster = 2;
        private const uint WsSystemmenue = 0x00080000;
        private const uint MfByCommand = 0x0000;
        private const uint MfGrayed = 0x0001;
        private const uint TpmReturnCmd = 0x0100;
        private const uint SwpRahmenNeu = 0x0020 | 0x0001 | 0x0002 | 0x0004 | 0x0010; // FRAMECHANGED, NOSIZE, NOMOVE, NOZORDER, NOACTIVATE
        private const int WmSystembefehl = 0x0112;

        /// <summary>Legt das Systemmenü an (bzw. liefert es) und gibt sein Handle zurück; 0, wenn es keins gibt.</summary>
        public static nint Systemmenue(nint hwnd) => GetSystemMenu(hwnd, false);

        /// <summary>Nimmt <c>WS_SYSMENU</c> aus dem Fensterstil und lässt Windows den Rahmen neu berechnen.</summary>
        public static void SystemmenueStilEntfernen(nint hwnd)
        {
            var stil = (uint)(long)GetWindowLongPtrW(hwnd, GwlStil);
            if ((stil & WsSystemmenue) == 0)
                return;
            _ = SetWindowLongPtrW(hwnd, GwlStil, (nint)(stil & ~WsSystemmenue));
            _ = SetWindowPos(hwnd, 0, 0, 0, 0, 0, SwpRahmenNeu);
        }

        /// <summary>Entfernt <c>WS_SYSMENU</c> aus dem neuen Stil einer <c>WM_STYLECHANGING</c>-Nachricht.</summary>
        public static void SystemmenueAusStilwechsel(nint stilwechsel)
        {
            if (stilwechsel == 0)
                return;
            var wechsel = Marshal.PtrToStructure<Stilwechsel>(stilwechsel);
            if ((wechsel.Neu & WsSystemmenue) == 0)
                return;
            wechsel.Neu &= ~WsSystemmenue;
            Marshal.StructureToPtr(wechsel, stilwechsel, fDeleteOld: false);
        }

        public static void Menuepunkt(nint menue, int befehl, bool aktiv) =>
            _ = EnableMenuItem(menue, (uint)befehl, MfByCommand | (aktiv ? 0 : MfGrayed));

        /// <summary>Zeigt ein Menü und gibt den gewählten Befehl zurück (0 ohne Auswahl).</summary>
        public static int MenueZeigen(nint menue, int x, int y, nint hwnd) => TrackPopupMenuEx(menue, TpmReturnCmd, x, y, hwnd, 0);

        public static void Befehl(nint hwnd, int befehl) => _ = PostMessageW(hwnd, WmSystembefehl, befehl, 0);

        [StructLayout(LayoutKind.Sequential)]
        private struct Stilwechsel
        {
            public uint Alt;
            public uint Neu;
        }

        [LibraryImport("user32.dll")]
        private static partial nint GetSystemMenu(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool zuruecksetzen);

        [LibraryImport("user32.dll")]
        private static partial nint GetWindowLongPtrW(nint hwnd, int index);

        [LibraryImport("user32.dll")]
        private static partial nint SetWindowLongPtrW(nint hwnd, int index, nint wert);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetWindowPos(nint hwnd, nint danach, int x, int y, int breite, int hoehe, uint flags);

        [LibraryImport("user32.dll")]
        private static partial int EnableMenuItem(nint menue, uint befehl, uint flags);

        [LibraryImport("user32.dll")]
        private static partial int TrackPopupMenuEx(nint menue, uint flags, int x, int y, nint hwnd, nint parameter);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool PostMessageW(nint hwnd, int nachricht, nint wParam, nint lParam);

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
        /// <summary><c>DWMSBT_NONE</c>: kein Systemhintergrund.</summary>
        public const int HintergrundKeiner = 1;

        /// <summary><c>DWMSBT_TRANSIENTWINDOW</c>: Acryl.</summary>
        public const int HintergrundAcryl = 3;

        private const int DunklerModus = 20;
        private const int EckenVorgabe = 33;
        private const int Randfarbe = 34;
        private const int Systemhintergrundtyp = 38;
        private const int EckenRund = 2;

        /// <summary>Setzt den Systemhintergrund (ab Windows 11 22H2); false, wenn DWM ihn ablehnt.</summary>
        public static bool Systemhintergrund(nint hwnd, int typ) =>
            DwmSetWindowAttribute(hwnd, Systemhintergrundtyp, ref typ, sizeof(int)) >= 0;

        /// <summary>Dehnt das Glas über das ganze Fenster aus (Ränder -1); WindowChrome tut das ebenso, hier zur Sicherheit.</summary>
        public static bool GlasAusdehnen(nint hwnd)
        {
            var raender = new Raender { Links = -1, Rechts = -1, Oben = -1, Unten = -1 };
            return DwmExtendFrameIntoClientArea(hwnd, ref raender) >= 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Raender
        {
            public int Links;
            public int Rechts;
            public int Oben;
            public int Unten;
        }

        [LibraryImport("dwmapi.dll")]
        private static partial int DwmExtendFrameIntoClientArea(nint hwnd, ref Raender raender);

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
