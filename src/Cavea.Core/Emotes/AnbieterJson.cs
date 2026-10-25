using System.Text.Json.Serialization;

namespace Cavea.Core.Emotes;

// Antworten der Emote-Anbieter, so wie ihre öffentlichen APIs sie liefern (Stand der Testdaten).
// Alle Felder sind nullbar, weil die Anbieter Felder weglassen oder auf null setzen.

/// <summary>7TV: Emote-Satz (<c>/v3/emote-sets/global</c>, <c>emote_set</c> eines Nutzers).</summary>
internal sealed class SiebenTvSatz
{
    [JsonPropertyName("emotes")] public IReadOnlyList<SiebenTvAktivesEmote>? Emotes { get; init; }
}

/// <summary>7TV: Twitch-Verknüpfung eines Nutzers (<c>/v3/users/twitch/{id}</c>).</summary>
internal sealed class SiebenTvNutzer
{
    [JsonPropertyName("emote_set")] public SiebenTvSatz? Satz { get; init; }
}

/// <summary>7TV: Emote in einem Satz; Name und Flags können vom Emote selbst abweichen.</summary>
internal sealed class SiebenTvAktivesEmote
{
    [JsonPropertyName("id")] public string? Id { get; init; }

    [JsonPropertyName("name")] public string? Name { get; init; }

    /// <summary>Bit 0: Nullbreite für diesen Satz.</summary>
    [JsonPropertyName("flags")] public int Flags { get; init; }

    [JsonPropertyName("data")] public SiebenTvEmoteDaten? Daten { get; init; }
}

internal sealed class SiebenTvEmoteDaten
{
    [JsonPropertyName("id")] public string? Id { get; init; }

    [JsonPropertyName("animated")] public bool Animiert { get; init; }

    /// <summary>Bit 8: Nullbreite als Eigenschaft des Emotes.</summary>
    [JsonPropertyName("flags")] public int Flags { get; init; }

    [JsonPropertyName("host")] public SiebenTvHost? Host { get; init; }
}

internal sealed class SiebenTvHost
{
    /// <summary>Protokollrelative Basisadresse, etwa „//cdn.7tv.app/emote/01F…“.</summary>
    [JsonPropertyName("url")] public string? Adresse { get; init; }

    [JsonPropertyName("files")] public IReadOnlyList<SiebenTvDatei>? Dateien { get; init; }
}

internal sealed class SiebenTvDatei
{
    /// <summary>Etwa „1x.png“ oder „4x.gif“.</summary>
    [JsonPropertyName("name")] public string? Name { get; init; }

    /// <summary>„PNG“, „GIF“, „WEBP“ oder „AVIF“.</summary>
    [JsonPropertyName("format")] public string? Format { get; init; }
}

/// <summary>BTTV: Emote (<c>/3/cached/emotes/global</c> sowie <c>channelEmotes</c>/<c>sharedEmotes</c>).</summary>
internal sealed class BttvEmoteDaten
{
    [JsonPropertyName("id")] public string? Id { get; init; }

    [JsonPropertyName("code")] public string? Code { get; init; }

    [JsonPropertyName("animated")] public bool Animiert { get; init; }

    /// <summary>Effekt-Modifier wie „w!“ oder „h!“.</summary>
    [JsonPropertyName("modifier")] public bool Modifier { get; init; }
}

/// <summary>BTTV: Kanal (<c>/3/cached/users/twitch/{id}</c>).</summary>
internal sealed class BttvKanal
{
    [JsonPropertyName("channelEmotes")] public IReadOnlyList<BttvEmoteDaten>? KanalEmotes { get; init; }

    [JsonPropertyName("sharedEmotes")] public IReadOnlyList<BttvEmoteDaten>? GeteilteEmotes { get; init; }
}

/// <summary>FFZ: globale Sätze (<c>/v1/set/global</c>); nur <c>default_sets</c> gelten für alle.</summary>
internal sealed class FfzGlobal
{
    [JsonPropertyName("default_sets")] public IReadOnlyList<long>? StandardSaetze { get; init; }

    [JsonPropertyName("sets")] public IReadOnlyDictionary<string, FfzSatz>? Saetze { get; init; }
}

/// <summary>FFZ: Raum eines Kanals (<c>/v1/room/id/{id}</c>).</summary>
internal sealed class FfzRaum
{
    [JsonPropertyName("sets")] public IReadOnlyDictionary<string, FfzSatz>? Saetze { get; init; }
}

internal sealed class FfzSatz
{
    [JsonPropertyName("emoticons")] public IReadOnlyList<FfzEmoteDaten>? Emotes { get; init; }
}

internal sealed class FfzEmoteDaten
{
    [JsonPropertyName("id")] public long Id { get; init; }

    [JsonPropertyName("name")] public string? Name { get; init; }

    /// <summary>Statische Bilder je Größe („1“, „2“, „4“); PNG.</summary>
    [JsonPropertyName("urls")] public IReadOnlyDictionary<string, string?>? Bilder { get; init; }

    /// <summary>Animierte Bilder je Größe; ohne Endung WebP, mit „.gif“ GIF.</summary>
    [JsonPropertyName("animated")] public IReadOnlyDictionary<string, string?>? Animiert { get; init; }

    [JsonPropertyName("modifier")] public bool Modifier { get; init; }

    /// <summary>Bit 0: verborgen (reiner Effekt).</summary>
    [JsonPropertyName("modifier_flags")] public int ModifierFlags { get; init; }
}

[JsonSerializable(typeof(SiebenTvSatz))]
[JsonSerializable(typeof(SiebenTvNutzer))]
[JsonSerializable(typeof(IReadOnlyList<BttvEmoteDaten>))]
[JsonSerializable(typeof(BttvKanal))]
[JsonSerializable(typeof(FfzGlobal))]
[JsonSerializable(typeof(FfzRaum))]
internal sealed partial class AnbieterJson : JsonSerializerContext;
