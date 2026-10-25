using Cavea.Core.Kanaele;

namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>Ein einzelner Schattenplayer für einen Kanal; trennt die Verwaltung von WebView2.</summary>
/// <remarks>Nur auf dem UI-Thread verwenden; <see cref="Geaendert"/> kommt dort.</remarks>
internal interface ISchattenplayer : IAsyncDisposable
{
    Kanal Kanal { get; }

    SchattenplayerZustand Zustand { get; }

    int MinutenGezaehlt { get; }

    DateTimeOffset? LetzteMinute { get; }

    string? Fehlermeldung { get; }

    event EventHandler? Geaendert;

    /// <summary>Baut die Kanalseite im Hintergrund auf; Fehler landen in <see cref="Zustand"/> und <see cref="Fehlermeldung"/>.</summary>
    void Starten();
}

internal interface ISchattenplayerFabrik
{
    ISchattenplayer Erzeugen(Kanal kanal);
}
