using System.Buffers;
using System.Net.WebSockets;
using System.Text;

namespace Cavea.Core.Twitch;

/// <summary>Eine Text-WebSocket-Verbindung; gekapselt, damit IRC und EventSub ohne Netz testbar sind.</summary>
/// <remarks>
/// Senden darf nicht parallel laufen, Empfangen ebenso nicht; Senden und Empfangen gleichzeitig ist erlaubt.
/// Schließen ist ein Senden (Close-Frame) und gehört daher unter dieselbe Sperre wie das Senden.
/// </remarks>
internal interface IWebSocketVerbindung : IAsyncDisposable
{
    /// <summary>Schließcode der Gegenseite (z. B. 4003 bei EventSub), sobald sie die Verbindung geschlossen hat.</summary>
    int? Schliesscode { get; }

    Task VerbindenAsync(Uri adresse, CancellationToken ct);

    Task SendenAsync(string text, CancellationToken ct);

    /// <returns>Den Text einer vollständigen Nachricht oder null, wenn die Gegenseite die Verbindung geschlossen hat.</returns>
    Task<string?> EmpfangenAsync(CancellationToken ct);

    /// <summary>Schließt die Verbindung geordnet (best effort, wirft nicht bei bereits toter Verbindung oder laufendem Senden).</summary>
    Task SchliessenAsync(CancellationToken ct);
}

/// <summary>Erzeugt neue, noch nicht verbundene WebSocket-Verbindungen.</summary>
internal interface IWebSocketFabrik
{
    IWebSocketVerbindung Erstellen();
}

internal sealed class ClientWebSocketFabrik : IWebSocketFabrik
{
    public IWebSocketVerbindung Erstellen() => new ClientWebSocketVerbindung();
}

/// <summary><see cref="IWebSocketVerbindung"/> über <see cref="ClientWebSocket"/>; Ping-Frames beantwortet .NET selbst.</summary>
internal sealed class ClientWebSocketVerbindung : IWebSocketVerbindung
{
    /// <summary>Schutz vor beliebig großen Nachrichten einer fehlerhaften Gegenstelle.</summary>
    private const int HoechsteNachrichtengroesse = 1024 * 1024;

    private readonly ClientWebSocket _socket = new();
    private readonly byte[] _puffer = new byte[16 * 1024];

    public int? Schliesscode => _socket.CloseStatus is { } status ? (int)status : null;

    public Task VerbindenAsync(Uri adresse, CancellationToken ct) => _socket.ConnectAsync(adresse, ct);

    public Task SendenAsync(string text, CancellationToken ct) =>
        _socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(text)), WebSocketMessageType.Text, endOfMessage: true, ct);

    public async Task<string?> EmpfangenAsync(CancellationToken ct)
    {
        var inhalt = new ArrayBufferWriter<byte>(_puffer.Length);
        while (true)
        {
            var ergebnis = await _socket.ReceiveAsync(_puffer.AsMemory(), ct).ConfigureAwait(false);
            if (ergebnis.MessageType == WebSocketMessageType.Close)
            {
                await SchliessenAsync(ct).ConfigureAwait(false);
                return null;
            }

            inhalt.Write(_puffer.AsSpan(0, ergebnis.Count));
            if (inhalt.WrittenCount > HoechsteNachrichtengroesse)
                throw new InvalidDataException("Die Gegenstelle hat eine zu große WebSocket-Nachricht gesendet.");
            if (ergebnis.EndOfMessage)
                return Encoding.UTF8.GetString(inhalt.WrittenSpan);
        }
    }

    public async Task SchliessenAsync(CancellationToken ct)
    {
        if (_socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived))
            return;
        try
        {
            await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException
                                       or InvalidOperationException)
        {
            // Die Verbindung ist ohnehin am Ende; ein gescheitertes Schließen ändert daran nichts. InvalidOperationException
            // kommt, wenn gerade noch gesendet wird: ClientWebSocket erlaubt kein Schließen neben einem laufenden Senden.
        }
    }

    public ValueTask DisposeAsync()
    {
        _socket.Dispose();
        return ValueTask.CompletedTask;
    }
}
