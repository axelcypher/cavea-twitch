using System.Diagnostics;

namespace Cavea.Core.Chat.Irc;

/// <summary>Gleitendes Zeitfenster: höchstens <c>anzahl</c> Vorgänge je <c>fenster</c>; wer darüber liegt, wartet.</summary>
/// <remarks>
/// <para>
/// Threadsicher. Wartende kommen streng in Ankunftsreihenfolge dran (FIFO): Eine eigene Warteschlange statt eines
/// <see cref="SemaphoreSlim"/>, das keine Reihenfolge zusagt. Ein abgebrochener Wartender verlässt die Schlange,
/// ohne einen Platz zu verbrauchen.
/// </para>
/// <para>
/// Jede Änderung endet in <see cref="Abgleichen"/>: Abgelaufene Vorgänge fallen aus dem Fenster, freie Plätze gehen sofort
/// in Reihenfolge an die Wartenden, und solange jemand wartet, steht der Timer auf dem Moment, in dem der nächste Platz
/// frei wird. Ein Timer, der zu spät feuert, oder eine Anfrage, die vor ihm eintrifft, kann so keinen Wartenden
/// verlieren. Gezählt wird mit der monotonen Uhr (<see cref="TimeProvider.GetTimestamp"/>), damit Sprünge der
/// Systemzeit das Fenster nicht verschieben.
/// </para>
/// </remarks>
internal sealed class Ratenbegrenzer : IDisposable
{
    private readonly int _anzahl;
    private readonly TimeSpan _fenster;
    private readonly TimeProvider _zeit;
    private readonly Lock _sperre = new();
    private readonly Queue<long> _zeitpunkte = new();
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
        _timer = zeit.CreateTimer(_ => TimerAbgelaufen(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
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

            // Erst abgleichen: Plätze, die inzwischen frei geworden sind, gehören denen, die schon warten.
            var jetzt = Abgleichen();
            if (_warteschlange.Count == 0 && _zeitpunkte.Count < _anzahl)
            {
                _zeitpunkte.Enqueue(jetzt);
                return Task.CompletedTask;
            }

            wartender = new Wartender();
            knoten = _warteschlange.AddLast(wartender);
            Abgleichen();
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

    private void TimerAbgelaufen()
    {
        lock (_sperre)
        {
            if (!_verworfen)
                Abgleichen();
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
                Abgleichen();
        }

        knoten.Value.Fertig.TrySetCanceled(ct);
    }

    /// <summary>
    /// Räumt abgelaufene Vorgänge ab, gibt freie Plätze in Reihenfolge an Wartende und stellt den Timer; nur unter der
    /// Sperre. Danach gilt: Wartet jemand, ist das Fenster voll und der Timer steht.
    /// </summary>
    /// <returns>Der Zeitstempel, mit dem abgeglichen wurde.</returns>
    private long Abgleichen()
    {
        var jetzt = _zeit.GetTimestamp();
        while (_zeitpunkte.Count > 0 && _zeit.GetElapsedTime(_zeitpunkte.Peek(), jetzt) >= _fenster)
            _zeitpunkte.Dequeue();

        while (_warteschlange.First is { } erster && _zeitpunkte.Count < _anzahl)
        {
            _warteschlange.RemoveFirst();
            _zeitpunkte.Enqueue(jetzt);
            erster.Value.Abmeldung.Unregister();

            // Fortsetzungen laufen asynchron (siehe Wartender), also nicht unter dieser Sperre.
            erster.Value.Fertig.TrySetResult();
        }

        if (_warteschlange.Count == 0)
        {
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return jetzt;
        }

        Debug.Assert(_zeitpunkte.Count == _anzahl, "Wer wartet, wartet nur auf ein volles Fenster.");
        var rest = _fenster - _zeit.GetElapsedTime(_zeitpunkte.Peek(), jetzt);
        _timer.Change(rest > TimeSpan.Zero ? rest : TimeSpan.FromTicks(1), Timeout.InfiniteTimeSpan);
        return jetzt;
    }

    private sealed class Wartender
    {
        public TaskCompletionSource Fertig { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Anmeldung am Abbruch-Token; nur unter der Sperre lesen und schreiben.</summary>
        public CancellationTokenRegistration Abmeldung { get; set; }
    }
}
