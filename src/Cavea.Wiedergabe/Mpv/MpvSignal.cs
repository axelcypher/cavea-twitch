namespace Cavea.Wiedergabe.Mpv;

/// <summary>Was ein <see cref="IMpvPlayer"/> von mpv meldet; kommt auf dem Ereignis-Thread des Players.</summary>
internal abstract record MpvSignal;

/// <summary><c>MPV_EVENT_START_FILE</c>: mpv beginnt, eine Datei zu öffnen.</summary>
internal sealed record MpvDateiStartet : MpvSignal;

/// <summary><c>MPV_EVENT_FILE_LOADED</c>: Datei geöffnet, Spuren bekannt.</summary>
internal sealed record MpvDateiGeladen : MpvSignal;

/// <summary><c>MPV_EVENT_PLAYBACK_RESTART</c>: Die Wiedergabe läuft (erstes Bild nach dem Laden).</summary>
internal sealed record MpvWiedergabeBegonnen : MpvSignal;

/// <summary>Eine beobachtete Eigenschaft (<c>core-idle</c>, <c>paused-for-cache</c>, <c>eof-reached</c>) hat sich geändert.</summary>
/// <param name="Wert">null, wenn die Eigenschaft gerade nicht verfügbar ist.</param>
internal sealed record MpvEigenschaftGeaendert(string Name, bool? Wert) : MpvSignal;

/// <summary><c>MPV_EVENT_END_FILE</c>.</summary>
/// <param name="Fehler">mpv-Fehlertext bei <see cref="MpvEndeGrund.Error"/>.</param>
internal sealed record MpvDateiende(MpvEndeGrund Grund, string? Fehler) : MpvSignal;

/// <summary>Ein asynchroner Befehl (etwa <c>loadfile</c>) ist gescheitert.</summary>
internal sealed record MpvBefehlFehlgeschlagen(string Befehl, string Fehler) : MpvSignal;

/// <summary>Klick oder Doppelklick ins Bild (über die eigenen Tastenbelegungen).</summary>
internal sealed record MpvKlick(bool Doppelt) : MpvSignal;

/// <summary>Der mpv-Kern hat sich beendet, ohne dass der Player freigegeben wurde.</summary>
internal sealed record MpvBeendet : MpvSignal;
