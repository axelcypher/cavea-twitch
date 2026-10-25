using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace Cavea.Prototyp.Schattenplayer;

internal static class Speicher
{
    /// <summary>Summe über alle WebView2-Prozesse der Umgebung (Browser, GPU, Renderer, Utility).</summary>
    public static (double ArbeitMb, double PrivatMb) Messen(CoreWebView2Environment umgebung)
    {
        long arbeit = 0, privat = 0;
        foreach (var info in umgebung.GetProcessInfos())
        {
            try
            {
                using var prozess = Process.GetProcessById(info.ProcessId);
                arbeit += prozess.WorkingSet64;
                privat += prozess.PrivateMemorySize64;
            }
            catch (ArgumentException)
            {
                // Prozess ist inzwischen beendet.
            }
        }

        return (arbeit / 1048576.0, privat / 1048576.0);
    }
}
