namespace Cavea.Core.Twitch;

/// <summary>
/// Wachsender Abstand zwischen Verbindungsversuchen: verdoppelt sich je Versuch bis <c>maximum</c>.
/// Die Hälfte des Abstands ist zufällig, damit nach einer Störung nicht alle Clients gleichzeitig wiederkommen.
/// </summary>
/// <remarks>Nicht threadsicher; gehört genau einer Verbindungsschleife.</remarks>
internal sealed class Backoff
{
    private readonly TimeSpan _basis;
    private readonly TimeSpan _maximum;
    private readonly Random _zufall;
    private int _versuche;

    public Backoff(TimeSpan basis, TimeSpan maximum, Random? zufall = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(basis, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximum, basis);
        _basis = basis;
        _maximum = maximum;
        _zufall = zufall ?? Random.Shared;
    }

    /// <summary>Abstand vor dem nächsten Versuch; zählt den Versuch mit.</summary>
    public TimeSpan Naechster()
    {
        var obergrenze = Math.Min(_maximum.TotalMilliseconds, _basis.TotalMilliseconds * Math.Pow(2, Math.Min(_versuche, 30)));
        _versuche++;
        return TimeSpan.FromMilliseconds(obergrenze / 2 + _zufall.NextDouble() * obergrenze / 2);
    }

    /// <summary>Nach einer erfolgreichen Verbindung wieder beim kleinsten Abstand beginnen.</summary>
    public void Zuruecksetzen() => _versuche = 0;
}
