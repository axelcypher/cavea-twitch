namespace Cavea.Wiedergabe.Schattenplayer;

internal enum UeberwachungsErgebnis
{
    Unveraendert,

    /// <summary>Der Zustand hat sich geändert.</summary>
    Geaendert,

    /// <summary>Zu lange kein minute-watched: Die Seite ist neu zu laden.</summary>
    NeuLaden,
}

/// <summary>
/// Bewertet, ob ein Schattenplayer zählt: <see cref="SchattenplayerZustand.Zaehlt"/> mit jedem minute-watched,
/// <see cref="SchattenplayerZustand.ZaehltNicht"/> nach mehr als 2 Minuten ohne, nach mehr als 5 Minuten ohne ist
/// die Seite neu zu laden. Bezug ist das letzte Ereignis oder das letzte (Neu-)Laden der Seite.
/// </summary>
/// <remarks>Nicht threadsicher; reine Zeitlogik ohne WebView2.</remarks>
internal sealed class SchattenplayerUeberwachung(DateTimeOffset start)
{
    public static readonly TimeSpan ZaehltNichtNach = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan NeuLadenNach = TimeSpan.FromMinutes(5);

    private DateTimeOffset _bezug = start;

    public SchattenplayerZustand Zustand { get; private set; } = SchattenplayerZustand.Startet;

    /// <summary>minute-watched seit dem Start dieses Schattenplayers.</summary>
    public int Minuten { get; private set; }

    public DateTimeOffset? LetzteMinute { get; private set; }

    /// <summary>Die Seite wurde (neu) aufgebaut; ein vorheriger Fehler ist damit überwunden.</summary>
    public void SeiteGeladen(DateTimeOffset jetzt)
    {
        _bezug = jetzt;
        if (Zustand == SchattenplayerZustand.Fehler)
            Zustand = SchattenplayerZustand.Startet;
    }

    public void MinuteGezaehlt(DateTimeOffset jetzt)
    {
        Minuten++;
        LetzteMinute = jetzt;
        _bezug = jetzt;
        Zustand = SchattenplayerZustand.Zaehlt;
    }

    /// <summary>Aufbau oder Laden ist gescheitert; bis zum nächsten <see cref="SeiteGeladen"/> wird nicht geprüft.</summary>
    public void Fehlgeschlagen() => Zustand = SchattenplayerZustand.Fehler;

    public UeberwachungsErgebnis Pruefen(DateTimeOffset jetzt)
    {
        if (Zustand == SchattenplayerZustand.Fehler)
            return UeberwachungsErgebnis.Unveraendert;

        var ohneMinute = jetzt - _bezug;
        if (ohneMinute > NeuLadenNach)
        {
            _bezug = jetzt;
            Zustand = SchattenplayerZustand.ZaehltNicht;
            return UeberwachungsErgebnis.NeuLaden;
        }

        if (ohneMinute > ZaehltNichtNach && Zustand != SchattenplayerZustand.ZaehltNicht)
        {
            Zustand = SchattenplayerZustand.ZaehltNicht;
            return UeberwachungsErgebnis.Geaendert;
        }

        return UeberwachungsErgebnis.Unveraendert;
    }
}
