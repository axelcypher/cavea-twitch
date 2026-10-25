using System.Threading.Channels;
using Cavea.Core.Twitch;

namespace Cavea.Core.Tests.Twitch.Hilfen;

/// <summary>WebSocket ohne Netz: Der Test schiebt eingehende Nachrichten hinein und liest Gesendetes aus.</summary>
internal sealed class FalscherWebSocket : IWebSocketVerbindung
{
    private readonly Channel<string?> _eingang = Channel.CreateUnbounded<string?>();
    private readonly Lock _sperre = new();
    private readonly List<string> _gesendet = [];

    public Uri? Adresse { get; private set; }

    public bool Geschlossen { get; private set; }

    public bool Verworfen { get; private set; }

    public int? Schliesscode { get; private set; }

    /// <summary>Wenn gesetzt, scheitert der Verbindungsaufbau damit.</summary>
    public Exception? VerbindenFehler { get; init; }

    public IReadOnlyList<string> Gesendet
    {
        get
        {
            lock (_sperre)
                return [.. _gesendet];
        }
    }

    /// <summary>Simuliert eine eingehende Nachricht.</summary>
    public void Empfange(string text) => _eingang.Writer.TryWrite(text);

    /// <summary>Simuliert, dass die Gegenseite schließt.</summary>
    public void GegenseiteSchliesst(int? code = null)
    {
        Schliesscode = code;
        _eingang.Writer.TryWrite(null);
    }

    /// <summary>Simuliert einen Verbindungsabbruch mit Ausnahme.</summary>
    public void Abbrechen() => _eingang.Writer.TryComplete(new IOException("Verbindung abgebrochen (Test)."));

    public Task VerbindenAsync(Uri adresse, CancellationToken ct)
    {
        Adresse = adresse;
        return VerbindenFehler is null ? Task.CompletedTask : Task.FromException(VerbindenFehler);
    }

    public Task SendenAsync(string text, CancellationToken ct)
    {
        if (Geschlossen)
            throw new IOException("Verbindung ist geschlossen (Test).");
        lock (_sperre)
            _gesendet.Add(text);
        return Task.CompletedTask;
    }

    public async Task<string?> EmpfangenAsync(CancellationToken ct)
    {
        try
        {
            return await _eingang.Reader.ReadAsync(ct);
        }
        catch (ChannelClosedException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
    }

    public Task SchliessenAsync(CancellationToken ct)
    {
        Geschlossen = true;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Verworfen = true;
        Geschlossen = true;
        _eingang.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }
}

/// <summary>Liefert der Reihe nach neue <see cref="FalscherWebSocket"/>s und merkt sie sich.</summary>
internal sealed class FalscheWebSocketFabrik : IWebSocketFabrik
{
    private readonly Lock _sperre = new();
    private readonly List<FalscherWebSocket> _sockets = [];
    private readonly Queue<FalscherWebSocket> _vorbereitet = new();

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

    public IWebSocketVerbindung Erstellen()
    {
        lock (_sperre)
        {
            var socket = _vorbereitet.Count > 0 ? _vorbereitet.Dequeue() : new FalscherWebSocket();
            _sockets.Add(socket);
            return socket;
        }
    }
}
