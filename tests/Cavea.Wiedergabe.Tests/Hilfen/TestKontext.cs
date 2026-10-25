namespace Cavea.Wiedergabe.Tests.Hilfen;

/// <summary>
/// Synchronisationskontext, der Posts sammelt, bis der Test sie mit <see cref="Abarbeiten"/> ausführt; ersetzt den
/// UI-Thread deterministisch.
/// </summary>
internal sealed class TestKontext : SynchronizationContext
{
    private readonly Lock _sperre = new();
    private readonly Queue<(SendOrPostCallback Rueckruf, object? Zustand)> _warteschlange = new();

    public override void Post(SendOrPostCallback d, object? state)
    {
        lock (_sperre)
            _warteschlange.Enqueue((d, state));
    }

    public override void Send(SendOrPostCallback d, object? state) => d(state);

    /// <returns>Wie viele Rückrufe ausgeführt wurden.</returns>
    public int Abarbeiten()
    {
        var anzahl = 0;
        while (true)
        {
            (SendOrPostCallback Rueckruf, object? Zustand) eintrag;
            lock (_sperre)
            {
                if (!_warteschlange.TryDequeue(out eintrag))
                    return anzahl;
            }

            eintrag.Rueckruf(eintrag.Zustand);
            anzahl++;
        }
    }
}
