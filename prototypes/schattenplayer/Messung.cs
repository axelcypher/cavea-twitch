using System.Globalization;
using System.Text.Json;

namespace Cavea.Prototyp.Schattenplayer;

/// <summary>Zustand des Videos auf der Kanalseite zu einem Zeitpunkt.</summary>
internal sealed record Messung(
    DateTime Zeit,
    string? Sichtbarkeit,
    bool Video,
    bool? Pausiert,
    bool? Stumm,
    double? Zeitpunkt,
    int? Bereitschaft,
    int? Hoehe,
    long? Bilder,
    long? Verworfen,
    string? Punkte,
    int? Chatzeilen)
{
    public const string CsvKopf =
        "zeit;kanal;sichtbarkeit;video;pausiert;stumm;zeitpunkt;delta_video_s;delta_wand_s;bilder;delta_bilder;" +
        "verworfen;hoehe;bereitschaft;punkte;chatzeilen;minute_watched;ram_arbeit_mb;ram_privat_mb";

    public static Messung AusJson(DateTime zeit, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        if (e.ValueKind != JsonValueKind.Object)
            return new Messung(zeit, null, false, null, null, null, null, null, null, null, null, null);

        return new Messung(
            zeit,
            Text(e, "sichtbarkeit"),
            Bool(e, "video") ?? false,
            Bool(e, "pausiert"),
            Bool(e, "stumm"),
            Zahl(e, "zeitpunkt"),
            (int?)Zahl(e, "bereitschaft"),
            (int?)Zahl(e, "hoehe"),
            (long?)Zahl(e, "bilder"),
            (long?)Zahl(e, "verworfen"),
            Text(e, "punkte"),
            (int?)Zahl(e, "chatzeilen"));
    }

    /// <summary>Was seit der vorigen Messung passiert ist. Sprünge zurück (Stream neu geladen) gelten als unbekannt.</summary>
    public Intervall SeitVorher(Messung vorher)
    {
        var wand = (Zeit - vorher.Zeit).TotalSeconds;
        double? video = Zeitpunkt - vorher.Zeitpunkt;
        long? bilder = Bilder - vorher.Bilder;
        return new Intervall(wand, video >= 0 ? video : null, bilder >= 0 ? bilder : null);
    }

    public string AlsCsv(string kanal, Messung? vorher, int minuteWatched, double ramArbeit, double ramPrivat)
    {
        var i = vorher is null ? null : SeitVorher(vorher);
        string[] felder =
        [
            Zeit.ToString("s", CultureInfo.InvariantCulture), kanal, Sichtbarkeit ?? "", Wert(Video), Wert(Pausiert), Wert(Stumm),
            Wert(Zeitpunkt), Wert(i?.Video), Wert(i?.Wand), Wert(Bilder), Wert(i?.Bilder), Wert(Verworfen), Wert(Hoehe),
            Wert(Bereitschaft), (Punkte ?? "").Replace(';', ','), Wert(Chatzeilen), Wert(minuteWatched), Wert(ramArbeit), Wert(ramPrivat),
        ];
        return string.Join(';', felder);
    }

    public string AlsZeile(string kanal, Messung? vorher, int minuteWatched, double ramArbeit)
    {
        var zustand = !Video ? "kein Video" : Pausiert == true ? "pausiert" : "läuft";
        var i = vorher is null ? null : SeitVorher(vorher);
        var fortschritt = i is null ? "" : FormattableString.Invariant($"Video +{i.Video?.ToString("0.0", CultureInfo.InvariantCulture) ?? "?"}s/{i.Wand:0.0}s  Bilder +{i.Bilder?.ToString() ?? "?"}");
        return FormattableString.Invariant($"{kanal}: {Sichtbarkeit ?? "?"}, {zustand}, {Hoehe?.ToString() ?? "?"}p  {fortschritt}  Chatzeilen {Chatzeilen?.ToString() ?? "?"}  minute-watched={minuteWatched}  RAM {ramArbeit:0} MB");
    }

    private static string Wert(object? wert) => wert switch
    {
        null => "",
        bool b => b ? "1" : "0",
        double d => d.ToString("0.###", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => wert.ToString() ?? "",
    };

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static bool? Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind is JsonValueKind.True or JsonValueKind.False ? p.GetBoolean() : null;

    private static double? Zahl(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : null;
}

internal sealed record Intervall(double Wand, double? Video, long? Bilder);
