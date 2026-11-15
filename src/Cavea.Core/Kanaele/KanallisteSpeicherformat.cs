using System.Text.Json.Serialization;

namespace Cavea.Core.Kanaele;

/// <summary>Inhalt von <c>kanalliste.json</c>: die Kanäle in Rangfolge und die IDs der Kanäle mit Autostart.</summary>
/// <remarks>
/// <see cref="Autostart"/> kam ohne neue Version dazu: Ältere Dateien haben es nicht (dann ohne Autostart), ältere
/// Cavea-Versionen überlesen es.
/// </remarks>
internal sealed record KanallisteSpeicherformat(int Version, IReadOnlyList<Kanal?>? Kanaele, IReadOnlyList<string?>? Autostart = null)
{
    public const int AktuelleVersion = 1;
}

/// <summary>Quellgenerierte Serialisierung von <c>kanalliste.json</c>.</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(KanallisteSpeicherformat))]
internal sealed partial class KanallisteJsonKontext : JsonSerializerContext;
