using System.Collections.Frozen;
using Cavea.Core.Emotes;

namespace Cavea.Core.Chat;

/// <summary>Unveränderliches Nachschlagen von Emotes nach Name (Groß-/Kleinschreibung zählt) und Id.</summary>
/// <remarks>Bei gleichem Namen gewinnt das zuerst übergebene Emote; so drückt die Reihenfolge den Vorrang aus.</remarks>
internal sealed class EmoteTabelle
{
    private readonly FrozenDictionary<string, Emote> _nachName;
    private readonly FrozenDictionary<string, Emote> _nachId;

    public EmoteTabelle(IEnumerable<Emote> nachVorrang)
    {
        ArgumentNullException.ThrowIfNull(nachVorrang);
        var nachName = new Dictionary<string, Emote>(StringComparer.Ordinal);
        var nachId = new Dictionary<string, Emote>(StringComparer.Ordinal);
        var alle = new List<Emote>();
        foreach (var emote in nachVorrang)
        {
            if (nachName.TryAdd(emote.Name, emote))
                alle.Add(emote);
            nachId.TryAdd(emote.Id, emote);
        }

        _nachName = nachName.ToFrozenDictionary(StringComparer.Ordinal);
        _nachId = nachId.ToFrozenDictionary(StringComparer.Ordinal);
        Alle = alle;
    }

    public static EmoteTabelle Leer { get; } = new([]);

    /// <summary>Alle Emotes ohne doppelte Namen, in Vorrangreihenfolge.</summary>
    public IReadOnlyList<Emote> Alle { get; }

    public Emote? NachName(string name) => _nachName.GetValueOrDefault(name);

    public Emote? NachId(string id) => _nachId.GetValueOrDefault(id);
}
