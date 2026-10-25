using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Cavea.Wiedergabe.Mpv;

/// <summary>WPF-Steuerelement, in dessen Kindfenster mpv zeichnet. Siehe <see cref="IMpvFenster"/>.</summary>
// Platzhalter des Gerüsts mit leerem Kindfenster; die Implementierung folgt mit der Wiedergabe.
public sealed class MpvHost : HwndHost, IMpvFenster
{
    public nint Fensterhandle { get; private set; }

    public event EventHandler? HandleErzeugt;

#pragma warning disable CS0067 // Wird mit der echten Implementierung ausgelöst.
    public event EventHandler? Doppelklick;

    public event EventHandler? Klick;
#pragma warning restore CS0067

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        Fensterhandle = CreateWindowEx(0, "static", "", WsChild | WsVisible | WsClipChildren, 0, 0, 1, 1, hwndParent.Handle, 0, 0, 0);
        HandleErzeugt?.Invoke(this, EventArgs.Empty);
        return new HandleRef(this, Fensterhandle);
    }

    protected override void DestroyWindowCore(HandleRef hwnd) => DestroyWindow(hwnd.Handle);

    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int WsClipChildren = 0x02000000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);
}
