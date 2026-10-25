using Cavea.Wiedergabe.Stream;

namespace Cavea.Wiedergabe.Mpv;

/// <summary>Leitet aus den mpv-Signalen einer geladenen Datei ab, ob der Stream startet, puffert oder spielt.</summary>
/// <remarks>Nicht threadsicher; gehört der Steuerung einer <see cref="StreamWiedergabe"/>.</remarks>
internal sealed class MpvLage
{
    private bool _begonnen;
    private bool _kernUntaetig = true;
    private bool _puffertFuerCache;

    /// <summary>Startet, bis mpv das erste Bild zeigt; danach Puffert oder Spielt.</summary>
    public WiedergabeZustand Zustand =>
        !_begonnen ? WiedergabeZustand.Startet
        : _kernUntaetig || _puffertFuerCache ? WiedergabeZustand.Puffert
        : WiedergabeZustand.Spielt;

    /// <summary>Für eine neue Datei.</summary>
    public void Zuruecksetzen()
    {
        _begonnen = false;
        _kernUntaetig = true;
        _puffertFuerCache = false;
    }

    public void Anwenden(MpvSignal signal)
    {
        switch (signal)
        {
            case MpvDateiStartet:
                Zuruecksetzen();
                break;
            case MpvWiedergabeBegonnen:
                _begonnen = true;
                break;
            case MpvEigenschaftGeaendert { Name: "core-idle" } e:
                _kernUntaetig = e.Wert ?? true;
                break;
            case MpvEigenschaftGeaendert { Name: "paused-for-cache" } e:
                _puffertFuerCache = e.Wert ?? false;
                break;
        }
    }
}
