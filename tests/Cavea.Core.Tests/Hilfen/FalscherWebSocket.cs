using System.Threading.Channels;
using Cavea.Core.Twitch;

namespace Cavea.Core.Tests.Hilfen;

/// <summary>WebSocket ohne Netz: Der Test schiebt eingehende Nachrichten hinein und liest Gesendetes aus.</summary>
/// <remarks>
/// <see cref="LeerlaufAsync"/> ist der Haken für deterministische Tests: Er meldet, dass alle hineingeschobenen Nachrichten
/// abgeholt sind und der Leser schon wieder auf die nächste wartet. Bei IRC heißt das: vollständig verarbeitet.
/// </remarks>
internal sealed class FalscherWebSocket : IWebSocketVerbindung
{
    private readonly Channel<string?> _eingang = Channel.CreateUnbounded<string?>();
    private readonly Lock _sperre = new();
    private readonly List<string> _gesendet = [];
    private readonly Signal _aenderung = new();
    private int _hineingeschoben;
    private int _abgeholt;
    private bool _wartet;
    private bool _sendetGerade;

    public Uri? Adresse { get; private set; }

    public bool Geschlossen { get; private set; }

    public bool Verworfen { get; private set; }

    public int? Schliesscode { get; private set; }

    /// <summary>Wenn gesetzt, scheitert der Verbindungsaufbau damit.</summary>
    public Exception? VerbindenFehler { get; init; }

    /// <summary>Wenn gesetzt, wirft das Schließen diese Ausnahme (etwa wie ClientWebSocket neben einem laufenden Senden).</summary>
    public Exception? SchliessenFehler { get; set; }

    /// <summary>Wenn gesetzt, hält jedes Senden an, bis die Aufgabe fertig ist.</summary>
    public Task? SendenSperre { get; set; }

    /// <summary>Wenn gesetzt, hält das Schließen an, bis die Aufgabe fertig ist.</summary>
    public Task? SchliessenSperre { get; set; }

    /// <summary>Ob das Schließen begonnen hat (auch wenn es noch an <see cref="SchliessenSperre"/> hängt).</summary>
    public bool SchliessenBegonnen { get; private set; }

    /// <summary>Ob jemals geschlossen wurde, während ein Senden lief (das verbietet ClientWebSocket).</summary>
    public bool SchliessenNebenSenden { get; private set; }

    public IReadOnlyList<string> Gesendet
    {
        get
        {
            lock (_sperre)
                return [.. _gesendet];
        }
    }

    /// <summary>Ob gerade ein Senden an <see cref="SendenSperre"/> hängt.</summary>
    public bool SendetGerade
    {
        get
        {
            lock (_sperre)
                return _sendetGerade;
        }
    }

    /// <summary>Simuliert eine eingehende Nachricht.</summary>
    public void Empfange(string text)
    {
        lock (_sperre)
            _hineingeschoben++;
        _eingang.Writer.TryWrite(text);
    }

    /// <summary>Schiebt eine Nachricht hinein und wartet, bis der Leser sie abgeholt hat und wieder wartet.</summary>
    public Task EmpfangeUndWarteAsync(string text)
    {
        Empfange(text);
        return LeerlaufAsync();
    }

    /// <summary>Wartet, bis alles Hineingeschobene abgeholt ist und der Leser wieder auf Neues wartet.</summary>
    public Task LeerlaufAsync() => _aenderung.BisAsync(
        () =>
        {
            lock (_sperre)
                return _wartet && _abgeholt == _hineingeschoben;
        },
        "Leser des falschen WebSockets im Leerlauf");

    /// <summary>Wartet, bis etwas gesendet wurde, das <paramref name="passt"/> erfüllt.</summary>
    public Task GesendetAsync(Func<string, bool> passt, string beschreibung) =>
        _aenderung.BisAsync(() => Gesendet.Any(passt), beschreibung);

    /// <summary>Wartet, bis das Schließen begonnen hat.</summary>
    public Task SchliessenBegonnenAsync() => _aenderung.BisAsync(() => SchliessenBegonnen, "Schließen begonnen");

    /// <summary>Wartet, bis ein Senden an <see cref="SendenSperre"/> hängt.</summary>
    public Task SendetGeradeAsync() => _aenderung.BisAsync(() => SendetGerade, "laufendes Senden");

    /// <summary>Simuliert, dass die Gegenseite schließt.</summary>
    public void GegenseiteSchliesst(int? code = null)
    {
        Schliesscode = code;
        lock (_sperre)
            _hineingeschoben++;
        _eingang.Writer.TryWrite(null);
    }

    /// <summary>Simuliert einen Verbindungsabbruch mit Ausnahme.</summary>
    public void Abbrechen() => _eingang.Writer.TryComplete(new IOException("Verbindung abgebrochen (Test)."));

    public Task VerbindenAsync(Uri adresse, CancellationToken ct)
    {
        Adresse = adresse;
        _aenderung.Melden();
        return VerbindenFehler is null ? Task.CompletedTask : Task.FromException(VerbindenFehler);
    }

    public async Task SendenAsync(string text, CancellationToken ct)
    {
        if (Geschlossen)
            throw new IOException("Verbindung ist geschlossen (Test).");

        if (SendenSperre is { } sperre)
        {
            lock (_sperre)
                _sendetGerade = true;
            _aenderung.Melden();
            try
            {
                await sperre.WaitAsync(ct);
            }
            finally
            {
                lock (_sperre)
                    _sendetGerade = false;
            }
        }

        lock (_sperre)
            _gesendet.Add(text);
        _aenderung.Melden();
    }

    public async Task<string?> EmpfangenAsync(CancellationToken ct)
    {
        try
        {
            if (!_eingang.Reader.TryRead(out var text))
            {
                lock (_sperre)
                    _wartet = true;
                _aenderung.Melden();
                text = await _eingang.Reader.ReadAsync(ct);
            }

            lock (_sperre)
            {
                _wartet = false;
                _abgeholt++;
            }

            return text;
        }
        catch (ChannelClosedException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
        finally
        {
            lock (_sperre)
                _wartet = false;
        }
    }

    public async Task SchliessenAsync(CancellationToken ct)
    {
        lock (_sperre)
        {
            if (_sendetGerade)
                SchliessenNebenSenden = true;
        }

        SchliessenBegonnen = true;
        _aenderung.Melden();

        if (SchliessenSperre is { } sperre)
            await sperre.WaitAsync(ct);

        Geschlossen = true;
        _aenderung.Melden();
        if (SchliessenFehler is { } fehler)
            throw fehler;
    }

    public ValueTask DisposeAsync()
    {
        Verworfen = true;
        Geschlossen = true;
        _eingang.Writer.TryComplete();
        _aenderung.Melden();
        return ValueTask.CompletedTask;
    }
}

/// <summary>Liefert der Reihe nach neue <see cref="FalscherWebSocket"/>s und merkt sie sich.</summary>
internal sealed class FalscheWebSocketFabrik : IWebSocketFabrik
{
    private readonly Lock _sperre = new();
    private readonly List<FalscherWebSocket> _sockets = [];
    private readonly Queue<FalscherWebSocket> _vorbereitet = new();
    private readonly Signal _aenderung = new();

    public IReadOnlyList<FalscherWebSocket> Sockets
    {
        get
        {
            lock (_sperre)
                return [.. _sockets];
        }
    }

    public FalscherWebSocket Letzter
    {
        get
        {
            lock (_sperre)
                return _sockets[^1];
        }
    }

    public int Anzahl
    {
        get
        {
            lock (_sperre)
                return _sockets.Count;
        }
    }

    /// <summary>Legt fest, welcher Socket als nächstes herausgegeben wird (z. B. einer, der beim Verbinden scheitert).</summary>
    public void Vorbereiten(FalscherWebSocket socket)
    {
        lock (_sperre)
            _vorbereitet.Enqueue(socket);
    }

    /// <summary>Wartet, bis der <paramref name="nummer"/>-te Socket erstellt ist und seinen Verbindungsaufbau begonnen hat.</summary>
    public async Task<FalscherWebSocket> VerbundenAsync(int nummer)
    {
        await _aenderung.BisAsync(() => Anzahl >= nummer && Sockets[nummer - 1].Adresse is not null, $"Socket {nummer} verbindet");
        return Sockets[nummer - 1];
    }

    public IWebSocketVerbindung Erstellen()
    {
        FalscherWebSocket socket;
        lock (_sperre)
        {
            socket = _vorbereitet.Count > 0 ? _vorbereitet.Dequeue() : new FalscherWebSocket();
            _sockets.Add(socket);
        }

        _aenderung.Melden();
        return new MeldenderSocket(socket, _aenderung);
    }

    /// <summary>Reicht an den falschen Socket weiter und meldet dabei der Fabrik, damit <see cref="VerbundenAsync"/> aufwacht.</summary>
    private sealed class MeldenderSocket(FalscherWebSocket socket, Signal signal) : IWebSocketVerbindung
    {
        public int? Schliesscode => socket.Schliesscode;

        public async Task VerbindenAsync(Uri adresse, CancellationToken ct)
        {
            try
            {
                await socket.VerbindenAsync(adresse, ct);
            }
            finally
            {
                signal.Melden();
            }
        }

        public Task SendenAsync(string text, CancellationToken ct) => socket.SendenAsync(text, ct);

        public Task<string?> EmpfangenAsync(CancellationToken ct) => socket.EmpfangenAsync(ct);

        public Task SchliessenAsync(CancellationToken ct) => socket.SchliessenAsync(ct);

        public ValueTask DisposeAsync() => socket.DisposeAsync();
    }
}
