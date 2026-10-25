using Microsoft.Extensions.Time.Testing;

namespace Cavea.Core.Tests.Hilfen;

/// <summary>
/// <see cref="FakeTimeProvider"/>, dessen Timer beobachtbar sind. Statt die Uhr in kleinen Schritten vorzustellen und
/// zu hoffen, dass Hintergrundcode seinen Timer schon gestellt hat, wartet ein Test auf genau den erwarteten Timer
/// und stellt die Uhr auf dessen Fälligkeit.
/// </summary>
internal sealed class TestUhr : FakeTimeProvider
{
    private readonly Lock _sperre = new();
    private readonly List<BeobachteterTimer> _timer = [];
    private readonly Signal _aenderung = new();
    private int _gestellt;

    public TestUhr()
        : base(TestWerte.Start)
    {
    }

    /// <summary>Wie oft insgesamt ein Timer gestellt wurde (Anlegen oder <c>Change</c> mit endlicher Fälligkeit).</summary>
    public int Gestellt
    {
        get
        {
            lock (_sperre)
                return _gestellt;
        }
    }

    /// <summary>Restzeiten aller gestellten Timer, aufsteigend.</summary>
    public IReadOnlyList<TimeSpan> Restzeiten
    {
        get
        {
            lock (_sperre)
            {
                // Fälligkeit nur einmal lesen: Ein Timer kann auf einem anderen Thread gerade feuern.
                var jetzt = GetUtcNow();
                return [.. _timer.Select(t => t.Faellig).OfType<DateTimeOffset>().Select(faellig => faellig - jetzt).Order()];
            }
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var timer = new BeobachteterTimer(this);
        timer.Innerer = base.CreateTimer(
            zustand =>
            {
                timer.Gefeuert();
                callback(zustand);
            },
            state,
            dueTime,
            period);
        lock (_sperre)
            _timer.Add(timer);
        timer.Stellen(dueTime, period);
        return timer;
    }

    /// <summary>Wartet, bis insgesamt mindestens <paramref name="anzahl"/> Timer gestellt wurden.</summary>
    public Task GestelltAsync(int anzahl, string beschreibung) =>
        _aenderung.BisAsync(() => Gestellt >= anzahl, beschreibung);

    /// <summary>Wartet auf einen gestellten Timer, dessen Restzeit <paramref name="passt"/> erfüllt, und liefert sie.</summary>
    public async Task<TimeSpan> TimerAsync(Func<TimeSpan, bool> passt, string beschreibung)
    {
        TimeSpan? gefunden = null;
        await _aenderung.BisAsync(
            () =>
            {
                gefunden = Restzeiten.Where(passt).Select(r => (TimeSpan?)r).FirstOrDefault();
                return gefunden is not null;
            },
            beschreibung);
        return gefunden!.Value;
    }

    /// <summary>Wartet auf einen passenden Timer und stellt die Uhr genau auf seine Fälligkeit.</summary>
    public async Task VorstellenZuTimerAsync(Func<TimeSpan, bool> passt, string beschreibung)
    {
        var rest = await TimerAsync(passt, beschreibung);
        if (rest > TimeSpan.Zero)
            Advance(rest);
    }

    /// <summary>Wartet, bis kein Timer mehr gestellt ist, etwa nachdem ein Dienst gestoppt wurde.</summary>
    public Task KeinTimerMehrAsync(string beschreibung) => _aenderung.BisAsync(() => Restzeiten.Count == 0, beschreibung);

    private void Geaendert(bool gestellt)
    {
        if (gestellt)
        {
            lock (_sperre)
                _gestellt++;
        }

        _aenderung.Melden();
    }

    /// <summary>Hülle um den Timer der Basisklasse, die Fälligkeit und Periode mitschreibt.</summary>
    private sealed class BeobachteterTimer(TestUhr uhr) : ITimer
    {
        private readonly Lock _sperre = new();
        private DateTimeOffset? _faellig;
        private TimeSpan _periode = Timeout.InfiniteTimeSpan;

        public ITimer Innerer { get; set; } = null!;

        public DateTimeOffset? Faellig
        {
            get
            {
                lock (_sperre)
                    return _faellig;
            }
        }

        public void Stellen(TimeSpan faellig, TimeSpan periode)
        {
            var gestellt = faellig != Timeout.InfiniteTimeSpan;
            lock (_sperre)
            {
                _faellig = gestellt ? uhr.GetUtcNow() + faellig : null;
                _periode = periode;
            }

            uhr.Geaendert(gestellt);
        }

        public void Gefeuert()
        {
            lock (_sperre)
            {
                _faellig = _faellig is { } bisher && _periode > TimeSpan.Zero && _periode != Timeout.InfiniteTimeSpan
                    ? bisher + _periode
                    : null;
            }

            uhr.Geaendert(gestellt: false);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            var ergebnis = Innerer.Change(dueTime, period);
            Stellen(dueTime, period);
            return ergebnis;
        }

        public void Dispose()
        {
            Innerer.Dispose();
            Abmelden();
        }

        public async ValueTask DisposeAsync()
        {
            await Innerer.DisposeAsync();
            Abmelden();
        }

        private void Abmelden()
        {
            lock (_sperre)
                _faellig = null;
            lock (uhr._sperre)
                uhr._timer.Remove(this);
            uhr.Geaendert(gestellt: false);
        }
    }
}
