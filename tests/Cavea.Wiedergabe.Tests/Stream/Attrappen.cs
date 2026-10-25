using System.Collections.Concurrent;
using Cavea.Wiedergabe.Mpv;
using Cavea.Wiedergabe.Streamlink;

namespace Cavea.Wiedergabe.Tests.Stream;

/// <summary>Streamlink-Ersatz: Jeder Start bleibt offen, bis der Test ihn erfüllt oder scheitern lässt.</summary>
internal sealed class StreamlinkAttrappe : IStreamlinkStarter
{
    private readonly Lock _sperre = new();
    private readonly List<Start> _starts = [];
    private int _qualitaetenAbfragen;

    public IReadOnlyList<Start> Starts
    {
        get
        {
            lock (_sperre)
                return [.. _starts];
        }
    }

    public int QualitaetenAbfragen => Volatile.Read(ref _qualitaetenAbfragen);

    public IReadOnlyList<string> Qualitaeten { get; set; } = [];

    public Task<IStreamlinkSitzung> StartenAsync(StreamlinkAuftrag auftrag, CancellationToken ct)
    {
        var start = new Start(auftrag, ct);
        lock (_sperre)
            _starts.Add(start);
        return start.Ergebnis.Task;
    }

    public Task<IReadOnlyList<string>> QualitaetenAsync(string login, string programm, CancellationToken ct)
    {
        Interlocked.Increment(ref _qualitaetenAbfragen);
        return Task.FromResult(Qualitaeten);
    }

    internal sealed class Start(StreamlinkAuftrag auftrag, CancellationToken ct)
    {
        public StreamlinkAuftrag Auftrag { get; } = auftrag;

        public CancellationToken Abbruch { get; } = ct;

        public TaskCompletionSource<IStreamlinkSitzung> Ergebnis { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public SitzungAttrappe Bereitstellen(int port)
        {
            var sitzung = new SitzungAttrappe(port);
            Ergebnis.SetResult(sitzung);
            return sitzung;
        }

        public void Scheitern(Exception fehler) => Ergebnis.SetException(fehler);
    }
}

internal sealed class SitzungAttrappe(int port) : IStreamlinkSitzung
{
    private readonly TaskCompletionSource<StreamlinkEnde> _ende = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _freigegeben;

    public Uri Adresse { get; } = new($"http://127.0.0.1:{port}/");

    public Task<StreamlinkEnde> Ende => _ende.Task;

    public bool Freigegeben => _freigegeben;

    public void Beenden(StreamlinkEnde ende) => _ende.TrySetResult(ende);

    public ValueTask DisposeAsync()
    {
        _freigegeben = true;
        _ende.TrySetResult(new StreamlinkEnde(1, null));
        return ValueTask.CompletedTask;
    }
}

internal sealed class MpvAttrappe : IMpvPlayerFabrik
{
    private readonly Lock _sperre = new();
    private readonly List<PlayerAttrappe> _player = [];

    public Exception? Fehler { get; set; }

    public IReadOnlyList<PlayerAttrappe> Player
    {
        get
        {
            lock (_sperre)
                return [.. _player];
        }
    }

    public IMpvPlayer Erzeugen(nint fensterhandle, MpvStart start, Action<MpvSignal> empfaenger)
    {
        if (Fehler is not null)
            throw Fehler;
        var player = new PlayerAttrappe(fensterhandle, start, empfaenger);
        lock (_sperre)
            _player.Add(player);
        return player;
    }
}

internal sealed class PlayerAttrappe(nint fensterhandle, MpvStart start, Action<MpvSignal> empfaenger) : IMpvPlayer
{
    private readonly ConcurrentQueue<string> _aufrufe = new();
    private volatile bool _freigegeben;

    public nint Fensterhandle { get; } = fensterhandle;

    public MpvStart Start { get; } = start;

    public IReadOnlyList<string> Aufrufe => [.. _aufrufe];

    public bool Freigegeben => _freigegeben;

    public void Laden(Uri adresse) => _aufrufe.Enqueue($"laden {adresse}");

    public void Anhalten() => _aufrufe.Enqueue("anhalten");

    public void LautstaerkeSetzen(int lautstaerke) => _aufrufe.Enqueue($"lautstaerke {lautstaerke}");

    public void StummSetzen(bool stumm) => _aufrufe.Enqueue($"stumm {stumm}");

    public void VideoSetzen(bool sichtbar) => _aufrufe.Enqueue($"video {sichtbar}");

    public ValueTask DisposeAsync()
    {
        _freigegeben = true;
        return ValueTask.CompletedTask;
    }

    public void Senden(MpvSignal signal) => empfaenger(signal);

    /// <summary>Was mpv beim erfolgreichen Öffnen eines Live-Streams meldet.</summary>
    public void SpieltAb()
    {
        Senden(new MpvDateiStartet());
        Senden(new MpvDateiGeladen());
        Senden(new MpvWiedergabeBegonnen());
        Senden(new MpvEigenschaftGeaendert("core-idle", false));
    }
}

internal sealed class FensterAttrappe : IMpvFenster, IMpvKlickZiel
{
    private int _klicks;
    private int _doppelklicks;

    public nint Fensterhandle { get; private set; }

    public int Klicks => Volatile.Read(ref _klicks);

    public int Doppelklicks => Volatile.Read(ref _doppelklicks);

    public event EventHandler? HandleErzeugt;

    public event EventHandler? Doppelklick
    {
        add { }
        remove { }
    }

    public event EventHandler? Klick
    {
        add { }
        remove { }
    }

    public void HandleErzeugen(nint handle)
    {
        Fensterhandle = handle;
        HandleErzeugt?.Invoke(this, EventArgs.Empty);
    }

    public void KlickMelden() => Interlocked.Increment(ref _klicks);

    public void DoppelklickMelden() => Interlocked.Increment(ref _doppelklicks);
}
