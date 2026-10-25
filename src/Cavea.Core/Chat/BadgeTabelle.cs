using System.Collections.Frozen;

namespace Cavea.Core.Chat;

/// <summary>Unveränderliches Nachschlagen von Badge-Versionen nach Satz und Version.</summary>
internal sealed class BadgeTabelle
{
    private readonly FrozenDictionary<(string Satz, string Version), BadgeVersion> _versionen;

    public BadgeTabelle(IEnumerable<BadgeSatz> saetze)
    {
        ArgumentNullException.ThrowIfNull(saetze);
        var versionen = new Dictionary<(string, string), BadgeVersion>();
        foreach (var satz in saetze)
        {
            foreach (var version in satz.Versionen)
                versionen.TryAdd((satz.SatzId, version.Id), version);
        }

        _versionen = versionen.ToFrozenDictionary();
    }

    public static BadgeTabelle Leer { get; } = new([]);

    public BadgeVersion? Finden(string satz, string version) => _versionen.GetValueOrDefault((satz, version));

    /// <summary>
    /// Löst den IRC-Tag <c>badges</c> („subscriber/12,premium/1“) auf: zuerst gegen die Kanal-Badges
    /// (eigene Abo- und Bits-Badges), dann gegen die globalen. Unbekannte Badges fallen weg.
    /// </summary>
    public static IReadOnlyList<Badge> Aufloesen(string? badgesTag, BadgeTabelle kanal, BadgeTabelle global)
    {
        if (string.IsNullOrEmpty(badgesTag))
            return [];

        var badges = new List<Badge>();
        foreach (var eintrag in badgesTag.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var schraegstrich = eintrag.IndexOf('/', StringComparison.Ordinal);
            if (schraegstrich <= 0 || schraegstrich == eintrag.Length - 1)
                continue;

            var satz = eintrag[..schraegstrich];
            var version = eintrag[(schraegstrich + 1)..];
            if ((kanal.Finden(satz, version) ?? global.Finden(satz, version)) is { } gefunden)
                badges.Add(new Badge(satz, version, gefunden.Titel, gefunden.Bild1x, gefunden.Bild2x));
        }

        return badges;
    }
}
