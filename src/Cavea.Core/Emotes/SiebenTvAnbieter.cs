using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Emotes;

/// <summary>7TV-Emotes über die REST-API v3; Kanäle werden über die Twitch-ID gefunden.</summary>
/// <remarks>
/// 7TV liefert jedes Emote als WebP, AVIF und dazu PNG (statisch) bzw. GIF (animiert). WPF dekodiert nur PNG und GIF
/// zuverlässig, deshalb nimmt der Anbieter genau diese.
/// </remarks>
internal sealed class SiebenTvAnbieter(IHttpClientFactory httpFabrik, TimeProvider zeit, ILogger<SiebenTvAnbieter> logger)
    : EmoteAnbieterBasis(httpFabrik, zeit, logger)
{
    /// <summary>Flag am Emote im Satz: Nullbreite (ActiveEmote, Bit 0).</summary>
    private const int AktivNullbreite = 1 << 0;

    /// <summary>Flag am Emote selbst: Nullbreite (Emote, Bit 8).</summary>
    private const int EmoteNullbreite = 1 << 8;

    public override EmoteQuelle Quelle => EmoteQuelle.SiebenTv;

    protected override string Anbietername => "7TV";

    protected override Uri GlobaleAdresse { get; } = new("https://7tv.io/v3/emote-sets/global");

    protected override Uri KanalAdresse(string kanalId) => new($"https://7tv.io/v3/users/twitch/{Uri.EscapeDataString(kanalId)}");

    protected override IReadOnlyList<Emote> GlobaleLesen(byte[] json) =>
        SatzLesen(JsonSerializer.Deserialize(json, AnbieterJson.Default.SiebenTvSatz));

    protected override IReadOnlyList<Emote> KanalLesen(byte[] json) =>
        SatzLesen(JsonSerializer.Deserialize(json, AnbieterJson.Default.SiebenTvNutzer)?.Satz);

    internal static IReadOnlyList<Emote> SatzLesen(SiebenTvSatz? satz)
    {
        var emotes = new List<Emote>();
        foreach (var aktiv in satz?.Emotes ?? [])
        {
            if (Umwandeln(aktiv) is { } emote)
                emotes.Add(emote);
        }

        return emotes;
    }

    private static Emote? Umwandeln(SiebenTvAktivesEmote aktiv)
    {
        var daten = aktiv.Daten;
        var id = daten?.Id ?? aktiv.Id;
        if (daten?.Host is not { } host || string.IsNullOrEmpty(id) || string.IsNullOrEmpty(aktiv.Name) || Https(host.Adresse) is null)
            return null;

        var format = daten.Animiert ? "GIF" : "PNG";
        var dateien = (host.Dateien ?? [])
            .Where(d => string.Equals(d.Format, format, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(d.Name))
            .Select(d => d.Name!)
            .ToList();

        var bild1x = Datei(dateien, "1x", "2x");
        if (bild1x is null)
            return null;

        var basis = host.Adresse!.TrimEnd('/');
        Uri Bild(string datei) => Https($"{basis}/{datei}")!;

        return new Emote(
            id,
            aktiv.Name,
            EmoteQuelle.SiebenTv,
            Bild(bild1x),
            Bild(Datei(dateien, "2x", "1x")!),
            Bild(Datei(dateien, "4x", "3x", "2x", "1x")!),
            daten.Animiert,
            Nullbreite: (aktiv.Flags & AktivNullbreite) != 0 || (daten.Flags & EmoteNullbreite) != 0);
    }

    /// <summary>Erste vorhandene Datei in der Reihenfolge der Wunschgrößen, etwa „4x.gif“.</summary>
    private static string? Datei(List<string> dateien, params string[] groessen) =>
        groessen
            .Select(groesse => dateien.FirstOrDefault(d => d.StartsWith(groesse + ".", StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(d => d is not null);
}
