using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cavea.Core.Twitch;

// Antworten und Anfragen der Twitch-APIs, so wie sie dev.twitch.tv dokumentiert. Alle Felder sind nullbar,
// weil Twitch Felder weglassen darf; die Aufrufer prüfen, was sie brauchen.

/// <summary>Antwort von <c>POST /oauth2/device</c>.</summary>
internal sealed class OAuthGeraeteAntwort
{
    [JsonPropertyName("device_code")] public string? GeraeteCode { get; init; }

    [JsonPropertyName("user_code")] public string? NutzerCode { get; init; }

    [JsonPropertyName("verification_uri")] public string? PruefAdresse { get; init; }

    [JsonPropertyName("expires_in")] public int GueltigSekunden { get; init; }

    [JsonPropertyName("interval")] public int IntervallSekunden { get; init; }
}

/// <summary>Antwort von <c>POST /oauth2/token</c> (Device-Code und Erneuerung).</summary>
internal sealed class OAuthTokenAntwort
{
    [JsonPropertyName("access_token")] public string? ZugriffsToken { get; init; }

    [JsonPropertyName("refresh_token")] public string? AktualisierungsToken { get; init; }

    [JsonPropertyName("expires_in")] public int GueltigSekunden { get; init; }

    /// <summary>Twitch liefert hier je nach Ablauf eine Liste oder eine durch Leerzeichen getrennte Zeichenkette.</summary>
    [JsonPropertyName("scope"), JsonConverter(typeof(TextOderListeKonverter))]
    public IReadOnlyList<string>? Berechtigungen { get; init; }
}

/// <summary>Antwort von <c>GET /oauth2/validate</c>.</summary>
internal sealed class OAuthPruefAntwort
{
    [JsonPropertyName("client_id")] public string? ClientId { get; init; }

    [JsonPropertyName("login")] public string? Login { get; init; }

    [JsonPropertyName("user_id")] public string? NutzerId { get; init; }

    [JsonPropertyName("scopes")] public IReadOnlyList<string>? Berechtigungen { get; init; }

    [JsonPropertyName("expires_in")] public int GueltigSekunden { get; init; }
}

/// <summary>Fehlerantwort von id.twitch.tv und Helix: <c>{"status":400,"message":"…"}</c>.</summary>
internal sealed class TwitchFehlerAntwort
{
    [JsonPropertyName("status")] public int Status { get; init; }

    [JsonPropertyName("error")] public string? Fehler { get; init; }

    [JsonPropertyName("message")] public string? Meldung { get; init; }
}

/// <summary>Eine Seite einer Helix-Liste.</summary>
internal sealed class HelixSeite<T>
{
    [JsonPropertyName("data")] public IReadOnlyList<T>? Daten { get; init; }

    [JsonPropertyName("pagination")] public HelixSeitenzeiger? Seitenzeiger { get; init; }
}

internal sealed class HelixSeitenzeiger
{
    [JsonPropertyName("cursor")] public string? Cursor { get; init; }
}

internal sealed class HelixNutzerDaten
{
    [JsonPropertyName("id")] public string? Id { get; init; }

    [JsonPropertyName("login")] public string? Login { get; init; }

    [JsonPropertyName("display_name")] public string? Anzeigename { get; init; }

    [JsonPropertyName("broadcaster_type")] public string? KanalTyp { get; init; }

    [JsonPropertyName("description")] public string? Beschreibung { get; init; }

    [JsonPropertyName("profile_image_url")] public string? Profilbild { get; init; }

    [JsonPropertyName("created_at")] public DateTimeOffset? ErstelltAm { get; init; }
}

internal sealed class HelixStreamDaten
{
    [JsonPropertyName("id")] public string? Id { get; init; }

    [JsonPropertyName("user_id")] public string? NutzerId { get; init; }

    [JsonPropertyName("type")] public string? Typ { get; init; }

    [JsonPropertyName("title")] public string? Titel { get; init; }

    [JsonPropertyName("game_id")] public string? KategorieId { get; init; }

    [JsonPropertyName("game_name")] public string? Kategorie { get; init; }

    [JsonPropertyName("viewer_count")] public int Zuschauer { get; init; }

    [JsonPropertyName("started_at")] public DateTimeOffset? GestartetAm { get; init; }
}

internal sealed class HelixGefolgtDaten
{
    [JsonPropertyName("broadcaster_id")] public string? KanalId { get; init; }

    [JsonPropertyName("broadcaster_login")] public string? KanalLogin { get; init; }

    [JsonPropertyName("broadcaster_name")] public string? KanalName { get; init; }
}

internal sealed class HelixBadgeSatzDaten
{
    [JsonPropertyName("set_id")] public string? SatzId { get; init; }

    [JsonPropertyName("versions")] public IReadOnlyList<HelixBadgeVersionDaten>? Versionen { get; init; }
}

internal sealed class HelixBadgeVersionDaten
{
    [JsonPropertyName("id")] public string? Id { get; init; }

    [JsonPropertyName("title")] public string? Titel { get; init; }

    [JsonPropertyName("image_url_1x")] public string? Bild1x { get; init; }

    [JsonPropertyName("image_url_2x")] public string? Bild2x { get; init; }

    [JsonPropertyName("image_url_4x")] public string? Bild4x { get; init; }
}

internal sealed class HelixEmoteDaten
{
    [JsonPropertyName("id")] public string? Id { get; init; }

    [JsonPropertyName("name")] public string? Name { get; init; }

    /// <summary>„static“ und/oder „animated“.</summary>
    [JsonPropertyName("format")] public IReadOnlyList<string>? Formate { get; init; }
}

/// <summary>Körper von <c>POST /helix/whispers</c>.</summary>
internal sealed class HelixFluesterAnfrage
{
    [JsonPropertyName("message")] public required string Nachricht { get; init; }
}

/// <summary>Körper von <c>POST /helix/eventsub/subscriptions</c>.</summary>
internal sealed class EventSubAboAnfrage
{
    [JsonPropertyName("type")] public required string Typ { get; init; }

    [JsonPropertyName("version")] public required string Version { get; init; }

    [JsonPropertyName("condition")] public required IReadOnlyDictionary<string, string> Bedingung { get; init; }

    [JsonPropertyName("transport")] public required EventSubTransport Transport { get; init; }
}

internal sealed class EventSubTransport
{
    [JsonPropertyName("method")] public required string Methode { get; init; }

    [JsonPropertyName("session_id")] public required string SitzungsId { get; init; }
}

/// <summary>Eine Nachricht des EventSub-WebSockets (welcome, keepalive, notification, reconnect, revocation).</summary>
internal sealed class EventSubNachricht
{
    [JsonPropertyName("metadata")] public EventSubMetadaten? Metadaten { get; init; }

    [JsonPropertyName("payload")] public EventSubNutzlast? Nutzlast { get; init; }
}

internal sealed class EventSubMetadaten
{
    [JsonPropertyName("message_id")] public string? NachrichtId { get; init; }

    [JsonPropertyName("message_type")] public string? NachrichtTyp { get; init; }

    /// <summary>RFC 3339 mit Nanosekunden; als Text, weil <see cref="DateTimeOffset"/> nur sieben Nachkommastellen kennt.</summary>
    [JsonPropertyName("message_timestamp")] public string? Zeitstempel { get; init; }

    [JsonPropertyName("subscription_type")] public string? AboTyp { get; init; }
}

internal sealed class EventSubNutzlast
{
    [JsonPropertyName("session")] public EventSubSitzungDaten? Sitzung { get; init; }

    [JsonPropertyName("subscription")] public EventSubAboDaten? Abo { get; init; }

    [JsonPropertyName("event")] public JsonElement? Ereignis { get; init; }
}

internal sealed class EventSubSitzungDaten
{
    [JsonPropertyName("id")] public string? Id { get; init; }

    [JsonPropertyName("keepalive_timeout_seconds")] public int? KeepaliveSekunden { get; init; }

    [JsonPropertyName("reconnect_url")] public string? NeuverbindungsAdresse { get; init; }
}

internal sealed class EventSubAboDaten
{
    [JsonPropertyName("type")] public string? Typ { get; init; }

    [JsonPropertyName("status")] public string? Status { get; init; }
}

/// <summary>Ereignis von <c>user.whisper.message</c> (Version 1).</summary>
internal sealed class FluesterEreignisDaten
{
    [JsonPropertyName("from_user_id")] public string? VonId { get; init; }

    [JsonPropertyName("from_user_login")] public string? VonLogin { get; init; }

    [JsonPropertyName("from_user_name")] public string? VonName { get; init; }

    [JsonPropertyName("to_user_id")] public string? AnId { get; init; }

    [JsonPropertyName("to_user_login")] public string? AnLogin { get; init; }

    [JsonPropertyName("to_user_name")] public string? AnName { get; init; }

    [JsonPropertyName("whisper_id")] public string? FluesterId { get; init; }

    [JsonPropertyName("whisper")] public FluesterInhalt? Fluestern { get; init; }
}

internal sealed class FluesterInhalt
{
    [JsonPropertyName("text")] public string? Text { get; init; }
}

/// <summary>Liest einen JSON-Wert, der entweder eine Liste von Texten oder ein Text mit Leerzeichen-Trennung ist.</summary>
internal sealed class TextOderListeKonverter : JsonConverter<IReadOnlyList<string>>
{
    public override IReadOnlyList<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.String:
                return (reader.GetString() ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            case JsonTokenType.StartArray:
                var liste = new List<string>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType == JsonTokenType.String && reader.GetString() is { Length: > 0 } wert)
                        liste.Add(wert);
                }

                return liste;
            default:
                throw new JsonException($"Unerwarteter JSON-Wert {reader.TokenType} für eine Liste von Texten.");
        }
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyList<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var eintrag in value)
            writer.WriteStringValue(eintrag);
        writer.WriteEndArray();
    }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(OAuthGeraeteAntwort))]
[JsonSerializable(typeof(OAuthTokenAntwort))]
[JsonSerializable(typeof(OAuthPruefAntwort))]
[JsonSerializable(typeof(TwitchFehlerAntwort))]
[JsonSerializable(typeof(HelixSeite<HelixNutzerDaten>))]
[JsonSerializable(typeof(HelixSeite<HelixStreamDaten>))]
[JsonSerializable(typeof(HelixSeite<HelixGefolgtDaten>))]
[JsonSerializable(typeof(HelixSeite<HelixBadgeSatzDaten>))]
[JsonSerializable(typeof(HelixSeite<HelixEmoteDaten>))]
[JsonSerializable(typeof(HelixFluesterAnfrage))]
[JsonSerializable(typeof(EventSubAboAnfrage))]
[JsonSerializable(typeof(EventSubNachricht))]
[JsonSerializable(typeof(FluesterEreignisDaten))]
internal sealed partial class TwitchJson : JsonSerializerContext;
