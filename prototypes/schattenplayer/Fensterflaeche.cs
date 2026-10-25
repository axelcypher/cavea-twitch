using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace Cavea.Prototyp.Schattenplayer;

/// <summary>Hält die WebView2 so groß wie die Client-Fläche ihres Fensters (in physischen Pixeln).</summary>
internal static class Fensterflaeche
{
    public static void Binden(Window fenster, CoreWebView2Controller controller)
    {
        void Anpassen()
        {
            if (GetClientRect(new WindowInteropHelper(fenster).Handle, out var r))
                controller.Bounds = new Rectangle(0, 0, r.Right, r.Bottom);
        }

        fenster.SizeChanged += (_, _) => Anpassen();
        Anpassen();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rechteck
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr hWnd, out Rechteck lpRect);
}
