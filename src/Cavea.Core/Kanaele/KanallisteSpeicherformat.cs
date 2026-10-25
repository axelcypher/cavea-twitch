using System.Text.Json.Serialization;

namespace Cavea.Core.Kanaele;

/// <summary>Inhalt von <c>kanalliste.json</c>: die Kanäle in Rangfolge.</summary>
internal sealed record KanallisteSpeicherformat(int Version, IReadOnlyList<Kanal?>? Kanaele)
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
