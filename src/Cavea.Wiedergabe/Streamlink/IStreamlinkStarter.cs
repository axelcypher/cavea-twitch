namespace Cavea.Wiedergabe.Streamlink;

/// <summary>Was eine Streamlink-Sitzung abspielen soll.</summary>
/// <param name="Programm">Eingestellter Pfad oder Name von streamlink.exe (siehe <see cref="StreamlinkSuche"/>).</param>
internal sealed record StreamlinkAuftrag(string Login, string Qualitaet, bool NiedrigeLatenz, string Programm);

/// <summary>Wie eine Streamlink-Sitzung endete.</summary>
/// <param name="Fehler">null bei regulärem Ende (Stream vorbei) oder wenn die Sitzung freigegeben wurde.</param>
internal sealed record StreamlinkEnde(int ExitCode, StreamlinkFehler? Fehler);

/// <summary>Ein laufender Streamlink-Server, der genau einen Stream unter <see cref="Adresse"/> ausliefert.</summary>
internal interface IStreamlinkSitzung : IAsyncDisposable
{
    /// <summary>Lokale HTTP-Adresse für mpv, z. B. <c>http://127.0.0.1:47602/</c>.</summary>
    Uri Adresse { get; }

    /// <summary>Wird erfüllt, sobald der Prozess beendet ist; schlägt nie fehl.</summary>
    Task<StreamlinkEnde> Ende { get; }
}

/// <summary>Startet Streamlink; trennt <see cref="Stream.StreamWiedergabe"/> von echten Prozessen.</summary>
internal interface IStreamlinkStarter
{
    /// <summary>Startet Streamlink und wartet, bis der lokale Server bereit ist.</summary>
    /// <exception cref="StreamlinkFehler">Wenn der Kanal nicht sendet, die Qualität fehlt oder Streamlink scheitert.</exception>
    Task<IStreamlinkSitzung> StartenAsync(StreamlinkAuftrag auftrag, CancellationToken ct);

    /// <summary>Fragt die verfügbaren Qualitäten per <c>streamlink --json</c> ab (siehe <see cref="StreamlinkQualitaeten"/>).</summary>
    Task<IReadOnlyList<string>> QualitaetenAsync(string login, string programm, CancellationToken ct);
}
