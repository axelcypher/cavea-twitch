namespace Cavea.Core.Emotes;

public enum EmoteQuelle
{
    Twitch,
    SiebenTv,
    Bttv,
    Ffz,
}

/// <summary>Ein Emote mit Bildadressen in drei Größen.</summary>
/// <param name="Bild1x">Bildadresse für 1x. Formate müssen WPF-dekodierbar sein: PNG für statische, GIF für animierte Emotes.</param>
/// <param name="Animiert">Ob <see cref="Bild1x"/> und Co. auf ein animiertes GIF zeigen.</param>
/// <param name="Nullbreite">7TV/BTTV-Overlay-Emote, das über das vorige Emote gelegt wird.</param>
public sealed record Emote(
    string Id,
    string Name,
    EmoteQuelle Quelle,
    Uri Bild1x,
    Uri Bild2x,
    Uri Bild4x,
    bool Animiert,
    bool Nullbreite)
{
    /// <summary>
    /// Effekt-Modifier (BTTV „w!“, „h!“ …, FFZ-Effekte wie „ffzHyper“): verändert bei Twitch-Erweiterungen ein
    /// benachbartes Emote und ist selbst kein Bild. Die Nachrichtenzerlegung blendet solche Wörter aus.
    /// </summary>
    public bool Modifikator { get; init; }
}

/// <summary>Liefert globale und kanalspezifische Emotes eines Anbieters (7TV, BTTV, FFZ).</summary>
/// <remarks>Ein Anbieter, der nicht erreichbar ist oder den Kanal nicht kennt, liefert eine leere Liste statt einer Ausnahme.</remarks>
public interface IEmoteAnbieter
{
    EmoteQuelle Quelle { get; }

    Task<IReadOnlyList<Emote>> GlobaleAsync(CancellationToken ct);

    Task<IReadOnlyList<Emote>> KanalAsync(string kanalId, CancellationToken ct);
}
