namespace Cavea.Core.Tests.Hilfen;

/// <summary>
/// Uhr, deren Zeit der Test vorstellt, ohne dass Timer von selbst feuern; das tun sie erst mit
/// <see cref="FaelligeAusloesen"/>. So lässt sich nachstellen, dass ein Betriebssystem-Timer zu spät kommt und
/// andere Aufrufe ihm zuvorkommen. Monotone Zeitstempel folgen der eingestellten Zeit.
/// </summary>
internal sealed class HandUhr : TimeProvider
{
    private readonly Lock _sperre = new();
    private readonly List<HandTimer> _timer = [];
    private DateTimeOffset _jetzt = TestWerte.Start;
    private TimeSpan _systemzeitVersatz;

    public DateTimeOffset Jetzt
    {
        get
        {
            lock (_sperre)
                return _jetzt;
        }
    }

    /// <summary>Restzeiten aller gestellten Timer, aufsteigend; negativ heißt überfällig, aber noch nicht gefeuert.</summary>
    public IReadOnlyList<TimeSpan> Restzeiten
    {
        get
        {
            lock (_sperre)
                return [.. _timer.Select(t => t.Faellig).OfType<DateTimeOffset>().Select(faellig => faellig - _jetzt).Order()];
        }
    }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_sperre)
            return _jetzt + _systemzeitVersatz;
    }

    public override long GetTimestamp() => Jetzt.UtcTicks;

    /// <summary>Verstellt nur die Systemuhr (<see cref="GetUtcNow"/>), etwa durch eine Zeitsynchronisation; die monotone Zeit läuft unbeirrt.</summary>
    public void SystemzeitVerstellen(TimeSpan sprung)
    {
        lock (_sperre)
            _systemzeitVersatz += sprung;
    }

    /// <summary>Stellt die Zeit vor; kein Timer feuert dabei.</summary>
    public void Vorstellen(TimeSpan dauer)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(dauer, TimeSpan.Zero);
        lock (_sperre)
            _jetzt += dauer;
    }

    /// <summary>Lässt alle fälligen Timer feuern, auch solche, die dabei neu fällig werden.</summary>
    public void FaelligeAusloesen()
    {
        while (true)
        {
            HandTimer? faellig;
            lock (_sperre)
            {
                faellig = _timer.Where(t => t.Faellig <= _jetzt).MinBy(t => t.Faellig);
                faellig?.Gefeuert();
            }

            if (faellig is null)
                return;
            faellig.Rueckruf();
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var timer = new HandTimer(this, () => callback(state));
        lock (_sperre)
            _timer.Add(timer);
        timer.Change(dueTime, period);
        return timer;
    }

    private sealed class HandTimer(HandUhr uhr, Action rueckruf) : ITimer
    {
        private TimeSpan _periode = Timeout.InfiniteTimeSpan;

        /// <summary>Nur unter der Sperre der Uhr.</summary>
        public DateTimeOffset? Faellig { get; private set; }

        public void Rueckruf() => rueckruf();

        /// <summary>Nur unter der Sperre der Uhr.</summary>
        public void Gefeuert() =>
            Faellig = _periode > TimeSpan.Zero && _periode != Timeout.InfiniteTimeSpan ? uhr._jetzt + _periode : null;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (uhr._sperre)
            {
                Faellig = dueTime == Timeout.InfiniteTimeSpan ? null : uhr._jetzt + dueTime;
                _periode = period;
            }

            return true;
        }

        public void Dispose()
        {
            lock (uhr._sperre)
            {
                Faellig = null;
                uhr._timer.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
