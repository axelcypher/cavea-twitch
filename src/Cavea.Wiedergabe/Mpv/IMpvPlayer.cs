namespace Cavea.Wiedergabe.Mpv;

/// <summary>Eine libmpv-Instanz, die in ein Fenster zeichnet.</summary>
/// <remarks>
/// Methoden sind threadsicher und blockieren nicht auf dem mpv-Kern; nach der Freigabe werden Aufrufe ignoriert.
/// <see cref="IAsyncDisposable.DisposeAsync"/> kehrt erst zurück, wenn mpv das Fenster nicht mehr benutzt.
/// </remarks>
internal interface IMpvPlayer : IAsyncDisposable
{
    /// <summary>Spielt die Adresse ab und ersetzt eine laufende Datei.</summary>
    void Laden(Uri adresse);

    /// <summary>Beendet die laufende Datei; mpv bleibt im Leerlauf.</summary>
    void Anhalten();

    /// <param name="lautstaerke">0 bis 100.</param>
    void LautstaerkeSetzen(int lautstaerke);

    void StummSetzen(bool stumm);

    /// <summary>Schaltet die Videospur ab (<c>vid=no</c>) oder wieder ein (<c>vid=auto</c>); Ton und Verbindung laufen weiter.</summary>
    void VideoSetzen(bool sichtbar);
}

/// <summary>Startwerte einer mpv-Instanz.</summary>
/// <param name="Sichtbar">false startet ohne Videospur, etwa für einen Stream in einem Hintergrund-Tab.</param>
internal sealed record MpvStart(bool NiedrigeLatenz, int Lautstaerke, bool Stumm, bool Sichtbar = true);

/// <summary>Erzeugt <see cref="IMpvPlayer"/>; trennt <see cref="Stream.StreamWiedergabe"/> von libmpv.</summary>
internal interface IMpvPlayerFabrik
{
    /// <param name="fensterhandle">Fenster, in dem mpv zeichnet (Option <c>wid</c>).</param>
    /// <param name="empfaenger">Bekommt alle Signale auf dem Ereignis-Thread des Players, auch die während des Starts.</param>
    /// <exception cref="MpvFehler">Wenn mpv sich nicht initialisieren lässt.</exception>
    /// <exception cref="DllNotFoundException">Wenn libmpv-2.dll fehlt.</exception>
    IMpvPlayer Erzeugen(nint fensterhandle, MpvStart start, Action<MpvSignal> empfaenger);
}

/// <summary>Ein Fehlercode aus libmpv.</summary>
internal sealed class MpvFehler : Exception
{
    public MpvFehler(string meldung, int code)
        : base(meldung) => Code = code;

    public int Code { get; }
}
