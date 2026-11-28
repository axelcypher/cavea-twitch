using System.Text.Json;
using System.Text.Json.Serialization;
using Cavea.Core.Einstellungen;

namespace Cavea.Core.Updates;

/// <summary>
/// Die reine Logik der Updates ohne Netz: welches Release der Liste angeboten wird und welche Prüfsumme die
/// Prüfsummendatei für eine Datei nennt.
/// </summary>
public static class ReleaseAuswahl
{
    /// <summary>
    /// Das neueste Release der Liste der GitHub-API (<c>GET /repos/{repo}/releases</c>), das der Kanal anbietet und das
    /// neuer ist als <paramref name="aktuell"/>, oder null.
    /// </summary>
    /// <remarks>
    /// Entwürfe zählen nicht; der Kanal <see cref="UpdateKanal.Stabil"/> überspringt Releases, die GitHub als Vorabversion
    /// kennzeichnet, und Versionen mit Vorabzusatz. Ein Release zählt nur mit dem Tag <c>v&lt;version&gt;</c>, dem
    /// Installer <see cref="UpdateQuelle.InstallerName"/> und <see cref="UpdateQuelle.Pruefsummendatei"/>, beide als
    /// Assets dieses Releases (API-Adresse des Repositorys, Download-Adresse unter seinem Tag). Ein Release, dessen
    /// Dateien noch hochgeladen werden, kommt bei der nächsten Prüfung.
    /// </remarks>
    /// <exception cref="UpdateFehler">Wenn die Antwort keine Release-Liste ist.</exception>
    public static UpdateRelease? Waehlen(ReadOnlySpan<byte> json, UpdateKanal kanal, SemVer aktuell)
    {
        ArgumentNullException.ThrowIfNull(aktuell);
        List<ApiRelease>? releases;
        try
        {
            releases = JsonSerializer.Deserialize(json, UpdateJson.Default.ListApiRelease);
        }
        catch (JsonException ex)
        {
            throw new UpdateFehler($"Unerwartete Antwort von GitHub: {ex.Message}", ex);
        }

        if (releases is null)
            throw new UpdateFehler("Unerwartete Antwort von GitHub: keine Release-Liste.");

        (SemVer Version, UpdateRelease Release)? bestes = null;
        foreach (var r in releases)
        {
            if (r.Entwurf || r.Tag is null || !r.Tag.StartsWith('v'))
                continue;
            // Genau „v<version>“, wie UpdateRelease.IstEcht es verlangt (kein „vv1.2.3“, kein „v 1.2.3“, kein „+build“).
            if (SemVer.Lesen(r.Tag[1..]) is not { } version || r.Tag != "v" + version)
                continue;
            if (kanal == UpdateKanal.Stabil && (r.Vorabversion || version.IstVorabversion))
                continue;
            if (version <= aktuell || (bestes is { } b && version <= b.Version))
                continue;

            var name = version.ToString();
            var installerName = UpdateQuelle.InstallerName(name);
            if (Asset(r, installerName) is not { } installer || Asset(r, UpdateQuelle.Pruefsummendatei) is not { } summen)
                continue;

            var release = new UpdateRelease
            {
                Version = name,
                Tag = r.Tag,
                Name = string.IsNullOrWhiteSpace(r.Name) ? $"Cavea {name}" : r.Name.Trim(),
                Notizen = Kuerzen((r.Text ?? string.Empty).Trim(), UpdateQuelle.MaxNotizen),
                Seite = UpdateQuelle.IstReleaseSeite(r.Seite) ? r.Seite! : UpdateQuelle.ReleaseSeite,
                VeroeffentlichtAm = r.VeroeffentlichtAm,
                Vorabversion = r.Vorabversion || version.IstVorabversion,
                Installer = installerName,
                InstallerAdresse = installer.ApiAdresse!,
                InstallerGroesse = Math.Max(0, installer.Groesse),
                PruefsummenAdresse = summen.ApiAdresse!,
            };
            bestes = (version, release);
        }

        return bestes?.Release;
    }

    /// <summary>Die SHA-256-Prüfsumme (Kleinbuchstaben), die die Prüfsummendatei für <paramref name="datei"/> nennt, oder null.</summary>
    /// <remarks>Format von <c>sha256sum</c>: je Zeile <c>&lt;64 Hex-Ziffern&gt; &lt;Leerzeichen&gt;&lt;Leerzeichen oder *&gt;&lt;Dateiname&gt;</c>.</remarks>
    public static string? ErwartetePruefsumme(string summen, string datei)
    {
        ArgumentNullException.ThrowIfNull(summen);
        foreach (var zeile in summen.Split('\n'))
        {
            var t = zeile.Trim();
            var trenner = t.IndexOfAny([' ', '\t']);
            if (trenner < 0)
                continue;
            var hash = t[..trenner];
            var name = t[trenner..].TrimStart().TrimStart('*').Trim();
            if (name == datei && hash.Length == 64 && hash.All(char.IsAsciiHexDigit))
                return hash.ToLowerInvariant();
        }

        return null;
    }

    /// <summary>Das Asset <paramref name="datei"/> des Releases, wenn es zu diesem Release und Repository gehört.</summary>
    private static ApiAsset? Asset(ApiRelease r, string datei) =>
        r.Assets?.FirstOrDefault(a =>
            a.Name == datei
            && a.DownloadAdresse == UpdateQuelle.DownloadAdresse(r.Tag!, datei)
            && UpdateQuelle.IstAssetAdresse(a.ApiAdresse));

    /// <summary>Kürzt auf höchstens <paramref name="max"/> Zeichen, ohne ein Ersatzzeichenpaar zu teilen.</summary>
    private static string Kuerzen(string text, int max)
    {
        if (text.Length <= max)
            return text;
        var ende = max;
        if (char.IsHighSurrogate(text[ende - 1]))
            ende--;
        return string.Concat(text.AsSpan(0, ende), "…");
    }
}

/// <summary>Ein Release in der Antwort der GitHub-API (nur die Felder, die Cavea liest).</summary>
internal sealed class ApiRelease
{
    [JsonPropertyName("tag_name")]
    public string? Tag { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("body")]
    public string? Text { get; set; }

    [JsonPropertyName("draft")]
    public bool Entwurf { get; set; }

    [JsonPropertyName("prerelease")]
    public bool Vorabversion { get; set; }

    [JsonPropertyName("html_url")]
    public string? Seite { get; set; }

    [JsonPropertyName("published_at")]
    public string? VeroeffentlichtAm { get; set; }

    [JsonPropertyName("assets")]
    public List<ApiAsset>? Assets { get; set; }
}

/// <summary>Ein Asset eines Releases.</summary>
internal sealed class ApiAsset
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>API-Adresse; mit <c>Accept: application/octet-stream</c> abgerufen liefert sie die Datei.</summary>
    [JsonPropertyName("url")]
    public string? ApiAdresse { get; set; }

    [JsonPropertyName("browser_download_url")]
    public string? DownloadAdresse { get; set; }

    [JsonPropertyName("size")]
    public long Groesse { get; set; }
}

/// <summary>Was der Updater zwischen zwei Starts behält (<c>update.json</c>); nie das Token.</summary>
internal sealed class UpdateZustandDatei
{
    public int Version { get; set; }

    /// <summary>Die letzte erfolgreiche Prüfung.</summary>
    public DateTimeOffset? LetztePruefung { get; set; }

    /// <summary>Das ETag der letzten Antwort und der Kanal, für den sie ausgewertet wurde.</summary>
    public string? ETag { get; set; }

    public UpdateKanal? ETagKanal { get; set; }

    /// <summary>Das Release, das diese Prüfung fand.</summary>
    public UpdateRelease? Release { get; set; }

    /// <summary>Die zuletzt angekündigte Version.</summary>
    public string? Angekuendigt { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<ApiRelease>))]
[JsonSerializable(typeof(UpdateZustandDatei))]
internal sealed partial class UpdateJson : JsonSerializerContext;
