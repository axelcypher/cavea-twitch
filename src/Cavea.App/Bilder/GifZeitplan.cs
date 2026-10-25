namespace Cavea.App.Bilder;

/// <summary>Zeitachse einer Animation: welches Einzelbild zu welchem Zeitpunkt sichtbar ist (Endlosschleife).</summary>
public sealed class GifZeitplan
{
    /// <summary>Verzögerungen bis einschließlich 10 ms gelten wie in Browsern als 100 ms.</summary>
    public static readonly TimeSpan StandardVerzoegerung = TimeSpan.FromMilliseconds(100);

    private readonly long[] _enden;

    /// <param name="verzoegerungen">Anzeigedauer je Einzelbild, bereits normalisiert (siehe <see cref="Normalisieren"/>).</param>
    public GifZeitplan(IReadOnlyList<TimeSpan> verzoegerungen)
    {
        ArgumentNullException.ThrowIfNull(verzoegerungen);
        if (verzoegerungen.Count == 0)
            throw new ArgumentException("Eine Animation braucht mindestens ein Einzelbild.", nameof(verzoegerungen));

        _enden = new long[verzoegerungen.Count];
        long summe = 0;
        for (var i = 0; i < verzoegerungen.Count; i++)
        {
            if (verzoegerungen[i] <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(verzoegerungen), "Verzögerungen müssen positiv sein.");
            summe += verzoegerungen[i].Ticks;
            _enden[i] = summe;
        }

        Verzoegerungen = verzoegerungen;
        Gesamtdauer = TimeSpan.FromTicks(summe);
    }

    /// <summary>Anzeigedauer je Einzelbild.</summary>
    public IReadOnlyList<TimeSpan> Verzoegerungen { get; }

    /// <summary>Dauer eines Durchlaufs.</summary>
    public TimeSpan Gesamtdauer { get; }

    /// <summary>GIF-Verzögerung in Hundertstelsekunden in eine Anzeigedauer umrechnen.</summary>
    public static TimeSpan Normalisieren(int hundertstelSekunden) =>
        hundertstelSekunden <= 1 ? StandardVerzoegerung : TimeSpan.FromMilliseconds(hundertstelSekunden * 10);

    /// <summary>Index des Einzelbilds, das nach <paramref name="vergangen"/> seit Start der Schleife sichtbar ist.</summary>
    public int FrameBei(TimeSpan vergangen)
    {
        if (_enden.Length == 1 || vergangen <= TimeSpan.Zero)
            return 0;

        var position = vergangen.Ticks % Gesamtdauer.Ticks;

        // Erstes Einzelbild, dessen Ende hinter der Position liegt.
        var index = Array.BinarySearch(_enden, position);
        return index >= 0 ? index + 1 : ~index;
    }
}
