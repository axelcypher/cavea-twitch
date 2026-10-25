namespace Cavea.Core.Chat.Irc;

/// <summary>Gleitendes Zeitfenster: höchstens <c>anzahl</c> Vorgänge je <c>fenster</c>; wer darüber liegt, wartet.</summary>
/// <remarks>Threadsicher; Wartende kommen in Ankunftsreihenfolge dran.</remarks>
internal sealed class Ratenbegrenzer
{
    private readonly int _anzahl;
    private readonly TimeSpan _fenster;
    private readonly TimeProvider _zeit;
    private readonly Queue<DateTimeOffset> _zeitpunkte = new();
    private readonly SemaphoreSlim _reihenfolge = new(1, 1);

    public Ratenbegrenzer(int anzahl, TimeSpan fenster, TimeProvider zeit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(anzahl, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(fenster, TimeSpan.Zero);
        _anzahl = anzahl;
        _fenster = fenster;
        _zeit = zeit;
    }

    /// <summary>Wartet, bis ein Vorgang erlaubt ist, und verbucht ihn.</summary>
    public async Task WartenAsync(CancellationToken ct)
    {
        await _reihenfolge.WaitAsync(ct);
        try
        {
            while (true)
            {
                var jetzt = _zeit.GetUtcNow();
                while (_zeitpunkte.Count > 0 && jetzt - _zeitpunkte.Peek() >= _fenster)
                    _zeitpunkte.Dequeue();

                if (_zeitpunkte.Count < _anzahl)
                {
                    _zeitpunkte.Enqueue(jetzt);
                    return;
                }

                await Task.Delay(_zeitpunkte.Peek() + _fenster - jetzt, _zeit, ct);
            }
        }
        finally
        {
            _reihenfolge.Release();
        }
    }
}
