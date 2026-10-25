using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Cavea.Core.Einstellungen;

/// <summary>Serialisierung von <c>einstellungen.json</c>.</summary>
/// <remarks>
/// Bewusst reflexionsbasiert statt quellgeneriert: Der Quellgenerator setzt in der Datei fehlende init-Eigenschaften
/// auf <c>default(T)</c> und überginge damit die Standardwerte aus <see cref="Einstellungen"/> (etwa Lautstärke 80
/// oder <c>TrackingAktiv = true</c>). Das würde jede neu hinzukommende Einstellung beim ersten Laden falsch belegen.
/// </remarks>
internal static class EinstellungenJson
{
    private static readonly JsonSerializerOptions Optionen = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    public static JsonTypeInfo<Einstellungen> TypInfo { get; } =
        (JsonTypeInfo<Einstellungen>)Optionen.GetTypeInfo(typeof(Einstellungen));
}
