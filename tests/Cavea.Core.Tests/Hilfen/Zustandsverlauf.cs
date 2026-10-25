using Cavea.Core.Chat;

namespace Cavea.Core.Tests.Hilfen;

/// <summary>
/// Schreibt die Zustandsmeldungen einer Verbindung mit, damit Tests den Verlauf prüfen und ereignisgesteuert auf einen
/// Zustand warten können. Anmelden mit <c>dienst.ZustandGeaendert += verlauf.Geaendert</c>.
/// </summary>
internal sealed class Zustandsverlauf(Func<VerbindungsZustand> lesen)
{
    private readonly Lock _sperre = new();
    private readonly List<VerbindungsZustand> _verlauf = [];
    private readonly Signal _aenderung = new();

    /// <summary>Alle gemeldeten Zustände in Reihenfolge.</summary>
    public IReadOnlyList<VerbindungsZustand> Verlauf
    {
        get
        {
            lock (_sperre)
                return [.. _verlauf];
        }
    }

    public void Geaendert(object? sender, EventArgs e)
    {
        lock (_sperre)
            _verlauf.Add(lesen());
        _aenderung.Melden();
    }

    /// <summary>Wartet, bis die Verbindung <paramref name="erwartet"/> meldet (oder schon hat).</summary>
    public Task BisAsync(VerbindungsZustand erwartet) => _aenderung.BisAsync(() => lesen() == erwartet, $"Zustand {erwartet}");
}
