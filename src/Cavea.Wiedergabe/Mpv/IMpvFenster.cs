namespace Cavea.Wiedergabe.Mpv;

/// <summary>
/// Vertrag des WPF-Steuerelements <c>MpvHost</c> (ein HwndHost), in dem mpv zeichnet.
/// Ein MpvHost gehört genau einer <see cref="Stream.IStreamWiedergabe"/> und wird beim Wechsel zwischen
/// Stream-Tab und Kachel im visuellen Baum umgehängt, nicht neu erzeugt.
/// </summary>
public interface IMpvFenster
{
    /// <summary>Handle des Kindfensters; <see cref="nint.Zero"/>, solange es noch nicht erzeugt ist.</summary>
    nint Fensterhandle { get; }

    /// <summary>Einmalig, sobald <see cref="Fensterhandle"/> gültig ist (UI-Thread).</summary>
    event EventHandler? HandleErzeugt;

    /// <summary>Doppelklick ins Bild (mpv schluckt Mausereignisse, deshalb eigenes Ereignis; UI-Thread).</summary>
    event EventHandler? Doppelklick;

    /// <summary>Klick ins Bild, z. B. um eine Kachel auszuwählen (UI-Thread).</summary>
    event EventHandler? Klick;
}
