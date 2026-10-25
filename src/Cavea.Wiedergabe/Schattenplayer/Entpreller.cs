namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>
/// Löst eine Aktion aus, sobald nach dem letzten <see cref="Anstossen"/> eine Ruhezeit vergangen ist, spätestens
/// aber eine Höchstwartezeit nach dem ersten noch offenen Anstoß.
/// </summary>
/// <remarks>Threadsicher. Die Aktion läuft auf dem Thread des Zeitgebers.</remarks>
internal sealed class Entpreller : IDisposable
{
    private readonly Lock _sperre = new();
    private readonly TimeSpan _ruhezeit;
    private readonly TimeSpan _hoechstwartezeit;
    private readonly Action _ausloesen;
    private readonly TimeProvider _zeit;
    private readonly ITimer _uhr;
    private DateTimeOffset? _ersterAnstoss;
    private bool _freigegeben;

    public Entpreller(TimeSpan ruhezeit, TimeSpan hoechstwartezeit, TimeProvider zeit, Action ausloesen)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(hoechstwartezeit, ruhezeit);
        ArgumentNullException.ThrowIfNull(zeit);
        ArgumentNullException.ThrowIfNull(ausloesen);
        _ruhezeit = ruhezeit;
        _hoechstwartezeit = hoechstwartezeit;
        _zeit = zeit;
        _ausloesen = ausloesen;
        _uhr = zeit.CreateTimer(_ => Faellig(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public void Anstossen()
    {
        lock (_sperre)
        {
            if (_freigegeben)
                return;
            var jetzt = _zeit.GetUtcNow();
            _ersterAnstoss ??= jetzt;
            var faellig = Spaetestens(jetzt + _ruhezeit, _ersterAnstoss.Value + _hoechstwartezeit);
            _uhr.Change(faellig - jetzt, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Verwirft einen offenen Anstoß.</summary>
    public void Abbrechen()
    {
        lock (_sperre)
        {
            _ersterAnstoss = null;
            if (!_freigegeben)
                _uhr.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        lock (_sperre)
        {
            if (_freigegeben)
                return;
            _freigegeben = true;
            _ersterAnstoss = null;
        }

        _uhr.Dispose();
    }

    private void Faellig()
    {
        lock (_sperre)
        {
            if (_freigegeben || _ersterAnstoss is null)
                return;
            _ersterAnstoss = null;
        }

        _ausloesen();
    }

    private static DateTimeOffset Spaetestens(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
}
