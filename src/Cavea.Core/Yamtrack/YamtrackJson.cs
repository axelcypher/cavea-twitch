using System.Text.Json.Serialization;

namespace Cavea.Core.Yamtrack;

// Anfragen und Antworten der Yamtrack-Tracker-API laut verbindlichem API-Vertrag (Twitch-Watchtime) sowie das
// Speicherformat der Warteschlange. Antwortfelder sind nullbar, weil ein Server Felder weglassen darf.

/// <summary>Körper von <c>POST /api/tracker/v1/scrobble</c> für den Medientyp <c>twitch</c>.</summary>
internal sealed class ScrobbleAnfrage
{
    public const string Medientyp = YamtrackKonto.TwitchTyp;
    public const string Quelle = "twitch";
    public const string ClientName = "cavea";
    public const string PlattformName = "Cavea";

    [JsonPropertyName("media_type")] public string MedienTyp { get; init; } = Medientyp;

    [JsonPropertyName("source")] public string Herkunft { get; init; } = Quelle;

    [JsonPropertyName("media_id")] public required string MedienId { get; init; }

    [JsonPropertyName("session_id")] public required string SitzungsId { get; init; }

    [JsonPropertyName("minutes")] public required int Minuten { get; init; }

    [JsonPropertyName("started_at")] public DateTimeOffset? GestartetAm { get; init; }

    [JsonPropertyName("ended_at")] public DateTimeOffset? BeendetAm { get; init; }

    [JsonPropertyName("client")] public string Client { get; init; } = ClientName;

    [JsonPropertyName("platform")] public string Plattform { get; init; } = PlattformName;

    [JsonPropertyName("channel")] public required ScrobbleKanal Kanal { get; init; }

    [JsonPropertyName("category")] public ScrobbleKategorie? Kategorie { get; init; }

    [JsonPropertyName("stream")] public ScrobbleStream? Stream { get; init; }

    public static ScrobbleAnfrage Aus(ScrobbleBericht bericht)
    {
        ArgumentNullException.ThrowIfNull(bericht);
        return new ScrobbleAnfrage
        {
            MedienId = bericht.KanalId,
            SitzungsId = bericht.SitzungsId,
            Minuten = bericht.Minuten,
            GestartetAm = AufSekunden(bericht.GestartetAm),
            BeendetAm = AufSekunden(bericht.BerichtetAm),
            Kanal = new ScrobbleKanal { Login = bericht.Login, Anzeigename = bericht.Anzeigename, Bild = bericht.Profilbild },
            Kategorie = string.IsNullOrEmpty(bericht.KategorieId)
                ? null
                : new ScrobbleKategorie { Id = bericht.KategorieId, Name = bericht.KategorieName ?? string.Empty },
            Stream = string.IsNullOrEmpty(bericht.StreamId)
                ? null
                : new ScrobbleStream { Id = bericht.StreamId, Titel = bericht.StreamTitel },
        };
    }

    /// <summary>UTC ohne Sekundenbruchteile, damit jeder ISO-8601-Leser den Zeitpunkt versteht.</summary>
    private static DateTimeOffset AufSekunden(DateTimeOffset zeit)
    {
        var utc = zeit.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - utc.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero);
    }
}

internal sealed class ScrobbleKanal
{
    [JsonPropertyName("login")] public required string Login { get; init; }

    [JsonPropertyName("display_name")] public required string Anzeigename { get; init; }

    [JsonPropertyName("image")] public string? Bild { get; init; }
}

internal sealed class ScrobbleKategorie
{
    [JsonPropertyName("id")] public required string Id { get; init; }

    [JsonPropertyName("name")] public required string Name { get; init; }
}

internal sealed class ScrobbleStream
{
    [JsonPropertyName("id")] public required string Id { get; init; }

    [JsonPropertyName("title")] public string? Titel { get; init; }
}

/// <summary>Antwort von <c>GET /api/tracker/v1/me</c>.</summary>
internal sealed class YamtrackMeAntwort
{
    [JsonPropertyName("api_version")] public int ApiVersion { get; init; }

    [JsonPropertyName("username")] public string? Nutzername { get; init; }

    [JsonPropertyName("scrobble_types")] public IReadOnlyList<string>? ScrobbleTypen { get; init; }
}

/// <summary>Fehlerantwort: <c>{"error": "session_conflict", "detail": "…"}</c>.</summary>
internal sealed class YamtrackFehlerAntwort
{
    [JsonPropertyName("error")] public string? Code { get; init; }

    [JsonPropertyName("detail")] public string? Detail { get; init; }
}

/// <summary>Speicherformat der Warteschlange (<c>yamtrack-warteschlange.json</c>).</summary>
internal sealed record WarteschlangenDatei
{
    public const int AktuelleVersion = 1;

    public int Version { get; init; } = AktuelleVersion;

    /// <summary>Berichte, die noch nicht bei Yamtrack angekommen sind, in Sendereihenfolge.</summary>
    public IReadOnlyList<ScrobbleBericht> Berichte { get; init; } = [];

    /// <summary>
    /// Ungemeldete Stände der beim Speichern laufenden Sitzungen. Nach einem Absturz gelten sie als letzter Bericht
    /// ihrer Sitzung, damit keine Minuten verloren gehen.
    /// </summary>
    public IReadOnlyList<ScrobbleBericht> Offen { get; init; } = [];
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ScrobbleAnfrage))]
[JsonSerializable(typeof(YamtrackMeAntwort))]
[JsonSerializable(typeof(YamtrackFehlerAntwort))]
internal sealed partial class YamtrackJson : JsonSerializerContext;

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(WarteschlangenDatei))]
internal sealed partial class WarteschlangenJson : JsonSerializerContext;
