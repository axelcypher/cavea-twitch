using Cavea.Core.Emotes;
using Cavea.Core.Kanaele;

namespace Cavea.Core.Chat;

public enum VerbindungsZustand
{
    Getrennt,
    Verbindet,
    Verbunden,

    /// <summary>Verbindung verloren, automatischer Neuaufbau mit wachsendem Abstand läuft.</summary>
    WiederVerbinden,
}

/// <summary>
/// Chat aller geöffneten Kanäle über eine gemeinsame Verbindung zu Twitch: empfängt, zerlegt Nachrichten
/// in Fragmente (Twitch-, 7TV-, BTTV-, FFZ-Emotes, Erwähnungen, Links), löst Badges auf und sendet.
/// </summary>
/// <remarks>
/// Ereignisse kommen auf einem Hintergrund-Thread; die Oberfläche muss selbst in ihren Thread wechseln.
/// Nach einem Neuaufbau tritt der Dienst allen Kanälen automatisch wieder bei.
/// </remarks>
public interface IChatDienst : IAsyncDisposable
{
    VerbindungsZustand Zustand { get; }

    event EventHandler? ZustandGeaendert;

    event EventHandler<ChatEreignis>? EreignisEmpfangen;

    /// <summary>Baut die Verbindung mit dem Zugang des angemeldeten Nutzers auf.</summary>
    Task VerbindenAsync(CancellationToken ct);

    /// <summary>Tritt dem Chat bei und lädt Badges und Emotes des Kanals. Mehrfaches Beitreten zählt mit (Referenzzählung).</summary>
    Task BeitretenAsync(Kanal kanal, CancellationToken ct);

    /// <summary>Gibt einen Beitritt frei; erst der letzte verlässt den Chat wirklich.</summary>
    Task VerlassenAsync(string kanalId, CancellationToken ct);

    /// <summary>Sendet eine Nachricht; die eigene Nachricht kommt als <see cref="ChatNachricht"/> mit IstEigene zurück.</summary>
    /// <param name="antwortAufNachrichtId">Id der Nachricht, auf die geantwortet wird, oder null.</param>
    /// <exception cref="Twitch.TwitchFehler">Wenn nicht verbunden oder nicht angemeldet.</exception>
    Task SendenAsync(string kanalId, string text, string? antwortAufNachrichtId, CancellationToken ct);

    /// <summary>Alle in diesem Kanal nutzbaren Emotes (für Autovervollständigung und Emote-Auswahl).</summary>
    IReadOnlyCollection<Emote> EmotesFuer(string kanalId);
}

/// <summary>Eine Flüsternachricht (Whisper).</summary>
public sealed record Fluesternachricht(string Id, ChatNutzer Von, ChatNutzer An, string Text, DateTimeOffset Zeit, bool IstEigene);

/// <summary>Flüstern über Helix (senden) und EventSub (empfangen).</summary>
/// <remarks>Ereignisse kommen auf einem Hintergrund-Thread.</remarks>
public interface IFluesterDienst : IAsyncDisposable
{
    VerbindungsZustand Zustand { get; }

    event EventHandler? ZustandGeaendert;

    event EventHandler<Fluesternachricht>? Empfangen;

    /// <summary>Verbindet sich mit EventSub und abonniert eingehende Whispers des angemeldeten Nutzers.</summary>
    Task StartenAsync(CancellationToken ct);

    /// <summary>Sendet und meldet die eigene Nachricht anschließend über <see cref="Empfangen"/> mit IstEigene.</summary>
    Task SendenAsync(string anLogin, string text, CancellationToken ct);
}
