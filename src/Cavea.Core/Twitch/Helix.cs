using Cavea.Core.Chat;
using Cavea.Core.Emotes;
using Cavea.Core.Kanaele;

namespace Cavea.Core.Twitch;

/// <summary>Öffentliches Profil eines Twitch-Nutzers, z. B. für die Nutzerkarte.</summary>
/// <param name="Typ">Art des Kanals laut Helix (<c>broadcaster_type</c>): „partner“, „affiliate“ oder null.</param>
public sealed record TwitchNutzer(
    string Id,
    string Login,
    string Anzeigename,
    Uri? Profilbild,
    DateTimeOffset ErstelltAm,
    string? Beschreibung,
    string? Typ)
{
    public Kanal AlsKanal() => new(Id, Login, Anzeigename);
}

/// <summary>Zugriff auf die offizielle Helix-API mit dem Zugang des angemeldeten Nutzers.</summary>
/// <remarks>
/// Methoden mit Listen teilen intern in Blöcke zu 100 auf. Rate-Limits (429) werden mit Rücksicht auf
/// <c>Ratelimit-Reset</c> wiederholt. Fehler kommen als <see cref="HelixFehler"/> oder <see cref="TwitchAnmeldeFehler"/>.
/// </remarks>
public interface IHelixClient
{
    Task<IReadOnlyList<TwitchNutzer>> NutzerNachLoginAsync(IEnumerable<string> logins, CancellationToken ct);

    Task<IReadOnlyList<TwitchNutzer>> NutzerNachIdAsync(IEnumerable<string> ids, CancellationToken ct);

    /// <summary>Status der Kanäle; offline Kanäle sind im Ergebnis als <see cref="LiveStatus.Offline"/> enthalten.</summary>
    Task<IReadOnlyList<LiveStatus>> LiveStatusAsync(IEnumerable<string> kanalIds, CancellationToken ct);

    Task<IReadOnlyList<Kanal>> GefolgteKanaeleAsync(CancellationToken ct);

    Task<IReadOnlyList<BadgeSatz>> GlobaleBadgesAsync(CancellationToken ct);

    Task<IReadOnlyList<BadgeSatz>> KanalBadgesAsync(string kanalId, CancellationToken ct);

    /// <summary>Emotes, die der angemeldete Nutzer benutzen darf (für eigene Nachrichten und die Autovervollständigung).</summary>
    Task<IReadOnlyList<Emote>> NutzerEmotesAsync(string? kanalId, CancellationToken ct);

    Task FluesternAsync(string anNutzerId, string text, CancellationToken ct);

    /// <summary>Legt ein EventSub-Abonnement für eine WebSocket-Sitzung an.</summary>
    Task EventSubAbonnierenAsync(string typ, string version, IReadOnlyDictionary<string, string> bedingung, string sitzungsId, CancellationToken ct);
}
