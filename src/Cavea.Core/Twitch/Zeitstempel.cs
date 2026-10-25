using System.Globalization;

namespace Cavea.Core.Twitch;

/// <summary>Zeitangaben, wie Twitch sie in IRC-Tags und EventSub-Nachrichten liefert.</summary>
internal static class Zeitstempel
{
    /// <summary>Liest RFC 3339; EventSub liefert Nanosekunden, <see cref="DateTimeOffset"/> kennt nur sieben Nachkommastellen.</summary>
    public static DateTimeOffset? Lesen(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var punkt = text.IndexOf('.', StringComparison.Ordinal);
        if (punkt >= 0)
        {
            var ende = punkt + 1;
            while (ende < text.Length && char.IsAsciiDigit(text[ende]))
                ende++;
            if (ende - punkt - 1 > 7)
                text = string.Concat(text.AsSpan(0, punkt + 8), text.AsSpan(ende));
        }

        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var zeit)
            ? zeit
            : null;
    }

    /// <summary>Liest Unix-Millisekunden wie im IRC-Tag <c>tmi-sent-ts</c>.</summary>
    public static DateTimeOffset? AusUnixMillisekunden(string? text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var millisekunden)
            ? DateTimeOffset.FromUnixTimeMilliseconds(millisekunden)
            : null;
}
