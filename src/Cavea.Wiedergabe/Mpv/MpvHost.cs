using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Cavea.Wiedergabe.Mpv;

/// <summary>
/// WPF-Steuerelement, in dessen Kindfenster mpv zeichnet. Siehe <see cref="IMpvFenster"/>.
/// </summary>
/// <remarks>
/// Das Kindfenster hat eine eigene Fensterklasse mit schwarzem Hintergrund. Wird das Steuerelement im visuellen Baum
/// umgehängt (Stream-Tab ↔ Kachel), parkt WPF das Fenster kurz und hängt es wieder ein; es wird dabei nicht neu
/// erzeugt, mpv zeichnet ohne Unterbrechung weiter. Zerstört wird es erst beim <see cref="HwndHost.Dispose()"/>,
/// das die Oberfläche erst nach der Freigabe der zugehörigen <see cref="Stream.IStreamWiedergabe"/> aufrufen darf.
/// </remarks>
public sealed partial class MpvHost : HwndHost, IMpvFenster, IMpvKlickZiel
{
    private const string Fensterklasse = "CaveaMpvHost";

    private bool _handleGemeldet;

    public nint Fensterhandle { get; private set; }

    public event EventHandler? HandleErzeugt;

    public event EventHandler? Doppelklick;

    public event EventHandler? Klick;

    /// <summary>Meldet einen Klick aus mpv auf dem UI-Thread; darf von jedem Thread kommen.</summary>
    void IMpvKlickZiel.KlickMelden() => AufUiThreadMelden(doppelt: false);

    /// <summary>Meldet einen Doppelklick aus mpv auf dem UI-Thread; darf von jedem Thread kommen.</summary>
    void IMpvKlickZiel.DoppelklickMelden() => AufUiThreadMelden(doppelt: true);

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        var instanz = Natives.GetModuleHandleW(null);
        Natives.KlasseRegistrieren(instanz);
        var handle = Natives.CreateWindowExW(
            0, Fensterklasse, string.Empty, Natives.WsChild | Natives.WsVisible | Natives.WsClipChildren | Natives.WsClipSiblings,
            0, 0, 1, 1, hwndParent.Handle, 0, instanz, 0);
        if (handle == 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Das Fenster für den Videoplayer ließ sich nicht anlegen.");

        Fensterhandle = handle;
        if (!_handleGemeldet)
        {
            _handleGemeldet = true;

            // Erst nach dem Einhängen durch HwndHost melden, damit Empfänger ein fertiges Fenster vorfinden.
            Dispatcher.BeginInvoke(() => HandleErzeugt?.Invoke(this, EventArgs.Empty));
        }

        return new HandleRef(this, handle);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        Natives.DestroyWindow(hwnd.Handle);
        Fensterhandle = 0;
    }

    protected override nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case Natives.WmSize:
                // mpv legt ein eigenes Kindfenster an; es soll immer die ganze Fläche füllen.
                Natives.KindfensterAnpassen(hwnd, Natives.LoWord(lParam), Natives.HiWord(lParam));
                break;

            // Klicks auf die schwarze Fläche, solange mpv (noch) kein Bild zeigt, etwa bei Offline.
            case Natives.WmLButtonDown:
                Klick?.Invoke(this, EventArgs.Empty);
                handled = true;
                return 0;
            case Natives.WmLButtonDblClk:
                Doppelklick?.Invoke(this, EventArgs.Empty);
                handled = true;
                return 0;
        }

        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    private void AufUiThreadMelden(bool doppelt)
    {
        if (Dispatcher.HasShutdownStarted)
            return;
        Dispatcher.BeginInvoke(() => (doppelt ? Doppelklick : Klick)?.Invoke(this, EventArgs.Empty));
    }

    private static partial class Natives
    {
        public const int WsChild = 0x40000000;
        public const int WsVisible = 0x10000000;
        public const int WsClipChildren = 0x02000000;
        public const int WsClipSiblings = 0x04000000;
        public const int WmSize = 0x0005;
        public const int WmLButtonDown = 0x0201;
        public const int WmLButtonDblClk = 0x0203;

        private const uint CsDblClks = 0x0008;
        private const int BlackBrush = 4;
        private const int IdcArrow = 32512;
        private const int ErrorClassAlreadyExists = 1410;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;
        private const uint SwpAsyncWindowPos = 0x4000;
        private const uint GwHwndNext = 2;
        private const uint GwChild = 5;

        private static readonly Lock RegistrierungsSperre = new();
        private static bool _registriert;

        public static int LoWord(nint wert) => (int)((long)wert & 0xFFFF);

        public static int HiWord(nint wert) => (int)(((long)wert >> 16) & 0xFFFF);

        public static unsafe void KlasseRegistrieren(nint instanz)
        {
            lock (RegistrierungsSperre)
            {
                if (_registriert)
                    return;

                // Die Fensterprozedur ist DefWindowProcW selbst; Nachrichten wertet HwndHost.WndProc aus.
                var user32 = NativeLibrary.Load("user32.dll");
                fixed (char* name = Fensterklasse)
                {
                    var klasse = new Fensterklassendaten
                    {
                        Groesse = (uint)sizeof(Fensterklassendaten),
                        Stil = CsDblClks,
                        Fensterprozedur = NativeLibrary.GetExport(user32, "DefWindowProcW"),
                        Instanz = instanz,
                        Mauszeiger = LoadCursorW(0, IdcArrow),
                        Hintergrund = GetStockObject(BlackBrush),
                        Klassenname = name,
                    };
                    if (RegisterClassExW(&klasse) == 0 && Marshal.GetLastPInvokeError() != ErrorClassAlreadyExists)
                        throw new Win32Exception(Marshal.GetLastPInvokeError(), "Die Fensterklasse für den Videoplayer ließ sich nicht registrieren.");
                }

                _registriert = true;
            }
        }

        public static void KindfensterAnpassen(nint fenster, int breite, int hoehe)
        {
            for (var kind = GetWindow(fenster, GwChild); kind != 0; kind = GetWindow(kind, GwHwndNext))
                SetWindowPos(kind, 0, 0, 0, breite, hoehe, SwpNoZOrder | SwpNoActivate | SwpAsyncWindowPos);
        }

        [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        public static partial nint CreateWindowExW(
            int exStyle, string className, string windowName, int style, int x, int y, int width, int height,
            nint parent, nint menu, nint instance, nint param);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool DestroyWindow(nint hwnd);

        [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
        public static partial nint GetModuleHandleW(string? moduleName);

        [LibraryImport("user32.dll", SetLastError = true)]
        private static unsafe partial ushort RegisterClassExW(Fensterklassendaten* klasse);

        [LibraryImport("user32.dll")]
        private static partial nint LoadCursorW(nint instance, nint cursorName);

        [LibraryImport("gdi32.dll")]
        private static partial nint GetStockObject(int objekt);

        [LibraryImport("user32.dll")]
        private static partial nint GetWindow(nint fenster, uint beziehung);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetWindowPos(nint fenster, nint danach, int x, int y, int breite, int hoehe, uint flags);

        /// <summary><c>WNDCLASSEXW</c>.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct Fensterklassendaten
        {
            public uint Groesse;
            public uint Stil;
            public nint Fensterprozedur;
            public int KlassenZusatz;
            public int FensterZusatz;
            public nint Instanz;
            public nint Symbol;
            public nint Mauszeiger;
            public nint Hintergrund;
            public char* Menuename;
            public char* Klassenname;
            public nint KleinesSymbol;
        }
    }
}

/// <summary>Über diese Schnittstelle meldet die Wiedergabe Klicks aus mpv an ihr <see cref="MpvHost"/>.</summary>
internal interface IMpvKlickZiel
{
    /// <summary>Löst <see cref="IMpvFenster.Klick"/> auf dem UI-Thread aus; von jedem Thread aufrufbar.</summary>
    void KlickMelden();

    /// <summary>Löst <see cref="IMpvFenster.Doppelklick"/> auf dem UI-Thread aus; von jedem Thread aufrufbar.</summary>
    void DoppelklickMelden();
}
