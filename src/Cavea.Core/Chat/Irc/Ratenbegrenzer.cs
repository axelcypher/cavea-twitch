namespace Cavea.Core.Chat.Irc;

/// <summary>Gleitendes Zeitfenster: höchstens <c>anzahl</c> Vorgänge je <c>fenster</c>; wer darüber liegt, wartet.</summary>
/// <remarks>
/// Threadsicher. Wartende kommen streng in Ankunftsreihenfolge dran (FIFO): Eine eigene Warteschlange statt eines
/// <see cref="SemaphoreSlim"/>, das keine Reihenfolge zusagt. Ein abgebrochener Wartender verlässt die Schlange,
/// ohne einen Platz zu verbrauchen. Ein einziger Timer weckt, sobald der älteste Vorgang aus dem Fenster fällt.
/// </remarks>
internal sealed class Ratenbegrenzer : IDisposable
{
    private readonly int _anzahl;
    private readonly TimeSpan _fenster;
    private readonly TimeProvider _zeit;
    private readonly Lock _sperre = new();
    private readonly Queue<DateTimeOffset> _zeitpunkte = new();
    private readonly LinkedList<Wartender> _warteschlange = new();
    private readonly ITimer _timer;
    private bool _verworfen;

    public Ratenbegrenzer(int anzahl, TimeSpan fenster, TimeProvider zeit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(anzahl, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(fenster, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(zeit);
        _anzahl = anzahl;
        _fenster = fenster;
        _zeit = zeit;
        _timer = zeit.CreateTimer(_ => Weiterreichen(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Wartet, bis ein Vorgang erlaubt ist, und verbucht ihn.</summary>
    /// <exception cref="OperationCanceledException">Wenn <paramref name="ct"/> vorher abbricht; dann wird nichts verbucht.</exception>
    /// <exception cref="ObjectDisposedException">Wenn der Begrenzer verworfen ist oder während des Wartens verworfen wird.</exception>
    public Task WartenAsync(CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return Task.FromCanceled(ct);

        Wartender wartender;
        LinkedListNode<Wartender> knoten;
        lock (_sperre)
        {
            ObjectDisposedException.ThrowIf(_verworfen, this);
            var jetzt = _zeit.GetUtcNow();
            Aufraeumen(jetzt);
            if (_warteschlange.Count == 0 && _zeitpunkte.Count < _anzahl)
            {
                _zeitpunkte.Enqueue(jetzt);
                return Task.CompletedTask;
            }

            wartender = new Wartender();
            knoten = _warteschlange.AddLast(wartender);
            TimerStellen(jetzt);
        }

        if (ct.CanBeCanceled)
        {
            // Außerhalb der Sperre anmelden: Ist ct inzwischen abgebrochen, läuft der Rückruf sofort auf diesem Thread.
            var abmeldung = ct.UnsafeRegister(
                static (zustand, abbruch) =>
                {
                    var (begrenzer, eintrag) = ((Ratenbegrenzer, LinkedListNode<Wartender>))zustand!;
                    begrenzer.Abbrechen(eintrag, abbruch);
                },
                (this, knoten));

            lock (_sperre)
            {
                if (knoten.List is null)
                    abmeldung.Unregister();
                else
                    wartender.Abmeldung = abmeldung;
            }
        }

        return wartender.Fertig.Task;
    }

    public void Dispose()
    {
        List<Wartender> wartende;
        lock (_sperre)
        {
            if (_verworfen)
                return;
            _verworfen = true;
            wartende = [.. _warteschlange];
            _warteschlange.Clear();
            foreach (var wartender in wartende)
                wartender.Abmeldung.Unregister();
        }

        _timer.Dispose();
        foreach (var wartender in wartende)
            wartender.Fertig.TrySetException(new ObjectDisposedException(nameof(Ratenbegrenzer)));
    }

    /// <summary>Gibt Wartende in Reihenfolge frei, solange Plätze im Fenster frei sind.</summary>
    private void Weiterreichen()
    {
        lock (_sperre)
        {
            if (_verworfen)
                return;

            var jetzt = _zeit.GetUtcNow();
            Aufraeumen(jetzt);
            while (_warteschlange.First is { } erster && _zeitpunkte.Count < _anzahl)
            {
                _warteschlange.RemoveFirst();
                _zeitpunkte.Enqueue(jetzt);
                erster.Value.Abmeldung.Unregister();
                erster.Value.Fertig.TrySetResult();
            }

            TimerStellen(jetzt);
        }
    }

    private void Abbrechen(LinkedListNode<Wartender> knoten, CancellationToken ct)
    {
        lock (_sperre)
        {
            // Schon freigegeben oder verworfen: nichts mehr zu tun.
            if (knoten.List is null)
                return;
            _warteschlange.Remove(knoten);
            if (!_verworfen)
                TimerStellen(_zeit.GetUtcNow());
        }

        knoten.Value.Fertig.TrySetCanceled(ct);
    }

    private void Aufraeumen(DateTimeOffset jetzt)
    {
        while (_zeitpunkte.Count > 0 && jetzt - _zeitpunkte.Peek() >= _fenster)
            _zeitpunkte.Dequeue();
    }

    /// <summary>Stellt den Timer auf den Moment, in dem der älteste Vorgang das Fenster verlässt; nur unter der Sperre.</summary>
    private void TimerStellen(DateTimeOffset jetzt)
    {
        if (_warteschlange.Count == 0 || _zeitpunkte.Count == 0)
        {
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }

        var faellig = _zeitpunkte.Peek() + _fenster - jetzt;
        _timer.Change(faellig > TimeSpan.Zero ? faellig : TimeSpan.FromTicks(1), Timeout.InfiniteTimeSpan);
    }

    private sealed class Wartender
    {
        public TaskCompletionSource Fertig { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Anmeldung am Abbruch-Token; nur unter der Sperre lesen und schreiben.</summary>
        public CancellationTokenRegistration Abmeldung { get; set; }
    }
}
