using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Emotes;

/// <summary>FrankerFaceZ-Emotes über die API v1; Kanäle werden über die Twitch-ID gefunden.</summary>
/// <remarks>
/// Statische Bilder sind PNG. Animierte liefert das CDN ohne Endung als WebP, mit angehängtem „.gif“ als GIF.
/// Modifier ohne Verborgen-Flag sind Überlagerungen (Nullbreite), mit Verborgen-Flag reine Effekte.
/// </remarks>
internal sealed class FfzAnbieter(IHttpClientFactory httpFabrik, TimeProvider zeit, ILogger<FfzAnbieter> logger)
    : EmoteAnbieterBasis(httpFabrik, zeit, logger)
{
    /// <summary>modifier_flags, Bit 0: Das Emote selbst wird nicht gezeigt.</summary>
    private const int Verborgen = 1 << 0;

    public override EmoteQuelle Quelle => EmoteQuelle.Ffz;

    protected override string Anbietername => "FFZ";

    protected override Uri GlobaleAdresse { get; } = new("https://api.frankerfacez.com/v1/set/global");

    protected override Uri KanalAdresse(string kanalId) => new($"https://api.frankerfacez.com/v1/room/id/{Uri.EscapeDataString(kanalId)}");

    protected override IReadOnlyList<Emote> GlobaleLesen(byte[] json)
    {
        var global = JsonSerializer.Deserialize(json, AnbieterJson.Default.FfzGlobal);
        if (global?.Saetze is not { } saetze)
            return [];

        // Nur die Standardsätze gelten für alle; die übrigen gehören zu bestimmten Nutzern.
        var standard = (global.StandardSaetze ?? []).Select(id => id.ToString(CultureInfo.InvariantCulture));
        return Umwandeln(standard.Select(id => saetze.GetValueOrDefault(id)).OfType<FfzSatz>());
    }

    protected override IReadOnlyList<Emote> KanalLesen(byte[] json) =>
        Umwandeln(JsonSerializer.Deserialize(json, AnbieterJson.Default.FfzRaum)?.Saetze?.Values ?? []);

    internal static IReadOnlyList<Emote> Umwandeln(IEnumerable<FfzSatz> saetze)
    {
        var emotes = new List<Emote>();
        foreach (var daten in saetze.SelectMany(s => s.Emotes ?? []))
        {
            if (Umwandeln(daten) is { } emote)
                emotes.Add(emote);
        }

        return emotes;
    }

    private static Emote? Umwandeln(FfzEmoteDaten daten)
    {
        if (string.IsNullOrEmpty(daten.Name))
            return null;

        var animiert = daten.Animiert?.Values.Any(a => !string.IsNullOrEmpty(a)) == true;
        var bilder = animiert ? daten.Animiert! : daten.Bilder ?? new Dictionary<string, string?>();

        Uri? Bild(params string[] groessen)
        {
            var adresse = groessen.Select(g => bilder.GetValueOrDefault(g)).FirstOrDefault(a => !string.IsNullOrEmpty(a));
            return Https(animiert && adresse is not null ? adresse + ".gif" : adresse);
        }

        if (Bild("1", "2", "4") is not { } bild1x)
            return null;

        var verborgen = (daten.ModifierFlags & Verborgen) != 0;
        return new Emote(
            daten.Id.ToString(CultureInfo.InvariantCulture),
            daten.Name,
            EmoteQuelle.Ffz,
            bild1x,
            Bild("2", "1") ?? bild1x,
            Bild("4", "2", "1") ?? bild1x,
            animiert,
            Nullbreite: daten.Modifier && !verborgen)
        {
            Modifikator = daten.Modifier && verborgen,
        };
    }
}
