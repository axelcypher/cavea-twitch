using System.Collections.Frozen;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Emotes;

/// <summary>BetterTTV-Emotes über die zwischengespeicherte API v3; Kanäle werden über die Twitch-ID gefunden.</summary>
/// <remarks>
/// Das CDN liefert jedes Emote als <c>{größe}.png</c>, animierte zusätzlich als <c>{größe}.gif</c>; die größte Stufe ist 3x.
/// </remarks>
internal sealed class BttvAnbieter(IHttpClientFactory httpFabrik, TimeProvider zeit, ILogger<BttvAnbieter> logger)
    : EmoteAnbieterBasis(httpFabrik, zeit, logger)
{
    /// <summary>BTTVs Overlay-Emotes. Die API kennzeichnet sie nicht, deshalb gilt wie in anderen Chat-Clients eine feste Liste.</summary>
    private static readonly FrozenSet<string> Ueberlagerungen =
        FrozenSet.Create(StringComparer.Ordinal, "SoSnowy", "IceCold", "SantaHat", "TopHat", "ReinDeer", "CandyCane", "cvMask", "cvHazmat");

    public override EmoteQuelle Quelle => EmoteQuelle.Bttv;

    protected override string Anbietername => "BTTV";

    protected override Uri GlobaleAdresse { get; } = new("https://api.betterttv.net/3/cached/emotes/global");

    protected override Uri KanalAdresse(string kanalId) =>
        new($"https://api.betterttv.net/3/cached/users/twitch/{Uri.EscapeDataString(kanalId)}");

    protected override IReadOnlyList<Emote> GlobaleLesen(byte[] json) =>
        Umwandeln(JsonSerializer.Deserialize(json, AnbieterJson.Default.IReadOnlyListBttvEmoteDaten));

    protected override IReadOnlyList<Emote> KanalLesen(byte[] json)
    {
        var kanal = JsonSerializer.Deserialize(json, AnbieterJson.Default.BttvKanal);
        return Umwandeln([.. kanal?.KanalEmotes ?? [], .. kanal?.GeteilteEmotes ?? []]);
    }

    internal static IReadOnlyList<Emote> Umwandeln(IReadOnlyList<BttvEmoteDaten>? liste)
    {
        var emotes = new List<Emote>();
        foreach (var daten in liste ?? [])
        {
            if (string.IsNullOrEmpty(daten.Id) || string.IsNullOrEmpty(daten.Code))
                continue;

            var endung = daten.Animiert ? "gif" : "png";
            Uri Bild(string groesse) => new($"https://cdn.betterttv.net/emote/{Uri.EscapeDataString(daten.Id)}/{groesse}.{endung}");

            emotes.Add(new Emote(daten.Id, daten.Code, EmoteQuelle.Bttv, Bild("1x"), Bild("2x"), Bild("3x"), daten.Animiert, Ueberlagerungen.Contains(daten.Code))
            {
                Modifikator = daten.Modifier,
            });
        }

        return emotes;
    }
}
