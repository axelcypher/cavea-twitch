using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Wiedergabe.Mpv;
using Cavea.Wiedergabe.Streamlink;
using Microsoft.Extensions.Logging;

namespace Cavea.Wiedergabe.Stream;

/// <summary>Erzeugt <see cref="StreamWiedergabe"/>n mit echtem Streamlink und libmpv.</summary>
/// <remarks>Threadsicher.</remarks>
public sealed class StreamWiedergabeFabrik : IStreamWiedergabeFabrik
{
    private readonly IEinstellungen _einstellungen;
    private readonly IStreamlinkStarter _streamlink;
    private readonly IMpvPlayerFabrik _mpvFabrik;
    private readonly ILoggerFactory _loggerFactory;
    private readonly TimeProvider _zeit;
    private readonly Func<string?> _libmpvProblem;
    private readonly Func<string, string?> _streamlinkFinden;

    public StreamWiedergabeFabrik(IEinstellungen einstellungen, ILoggerFactory loggerFactory, TimeProvider zeit)
        : this(
            einstellungen,
            new StreamlinkStarter(loggerFactory, zeit),
            new MpvPlayerFabrik(loggerFactory),
            loggerFactory,
            zeit,
            LibmpvPruefung.Problem,
            StreamlinkSuche.Finden)
    {
    }

    internal StreamWiedergabeFabrik(
        IEinstellungen einstellungen,
        IStreamlinkStarter streamlink,
        IMpvPlayerFabrik mpvFabrik,
        ILoggerFactory loggerFactory,
        TimeProvider zeit,
        Func<string?> libmpvProblem,
        Func<string, string?> streamlinkFinden)
    {
        ArgumentNullException.ThrowIfNull(einstellungen);
        ArgumentNullException.ThrowIfNull(streamlink);
        ArgumentNullException.ThrowIfNull(mpvFabrik);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        ArgumentNullException.ThrowIfNull(zeit);
        ArgumentNullException.ThrowIfNull(libmpvProblem);
        ArgumentNullException.ThrowIfNull(streamlinkFinden);
        _einstellungen = einstellungen;
        _streamlink = streamlink;
        _mpvFabrik = mpvFabrik;
        _loggerFactory = loggerFactory;
        _zeit = zeit;
        _libmpvProblem = libmpvProblem;
        _streamlinkFinden = streamlinkFinden;
    }

    /// <summary>Prüft libmpv-2.dll (ladbar, Client-API 2.x) und ob streamlink.exe zu finden ist.</summary>
    /// <param name="problem">Alle fehlenden Teile, je Zeile eine deutsche Erklärung; sonst null.</param>
    public bool IstBereit(out string? problem)
    {
        var probleme = new List<string>(2);
        if (_libmpvProblem() is { } libmpv)
            probleme.Add(libmpv);

        var streamlink = _einstellungen.Aktuell.StreamlinkPfad;
        if (_streamlinkFinden(streamlink) is null)
            probleme.Add(StreamlinkFehler.NichtGefunden(streamlink).Message);

        problem = probleme.Count == 0 ? null : string.Join(Environment.NewLine, probleme);
        return problem is null;
    }

    /// <exception cref="ArgumentException">Wenn der Login des Kanals kein gültiger Twitch-Login ist.</exception>
    public IStreamWiedergabe Erzeugen(Kanal kanal) =>
        new StreamWiedergabe(kanal, _streamlink, _mpvFabrik, _einstellungen, _loggerFactory.CreateLogger<StreamWiedergabe>(), _zeit);
}
