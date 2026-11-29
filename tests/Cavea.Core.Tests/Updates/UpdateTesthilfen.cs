using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Updates;

namespace Cavea.Core.Tests.Updates;

/// <summary>Release-Listen im Format der GitHub-API.</summary>
internal static class Releases
{
    private static int _naechsteId = 1000;

    /// <summary>Eine neue Asset-Nummer, damit jede Datei ihre eigene API-Adresse hat.</summary>
    public static string NeueAssetAdresse() => UpdateQuelle.AssetApiPraefix + Interlocked.Increment(ref _naechsteId);

    /// <summary>Ein Release mit Installer und Prüfsummendatei (oder ohne Dateien).</summary>
    public static JsonObject Release(string tag, bool vorab = false, bool entwurf = false, bool dateien = true, long groesse = 100)
    {
        var version = tag.TrimStart('v');
        var assets = new JsonArray();
        if (dateien)
        {
            assets.Add(Asset(tag, UpdateQuelle.InstallerName(version), groesse));
            assets.Add(Asset(tag, UpdateQuelle.Pruefsummendatei, 2));
        }

        return new JsonObject
        {
            ["tag_name"] = tag,
            ["name"] = $"Cavea {version}",
            ["body"] = "Notizen",
            ["draft"] = entwurf,
            ["prerelease"] = vorab,
            ["html_url"] = $"{UpdateQuelle.ReleaseSeite}/tag/{tag}",
            ["published_at"] = "2026-11-20T10:00:00Z",
            ["assets"] = assets,
        };
    }

    public static JsonObject Asset(string tag, string name, long groesse) => new()
    {
        ["name"] = name,
        ["url"] = NeueAssetAdresse(),
        ["browser_download_url"] = UpdateQuelle.DownloadAdresse(tag, name),
        ["size"] = groesse,
    };

    public static byte[] Liste(params JsonObject[] releases) =>
        JsonSerializer.SerializeToUtf8Bytes(new JsonArray([.. releases.Select(r => r.DeepClone())]));

    public static string Hex(byte[] daten) => Convert.ToHexStringLower(SHA256.HashData(daten));
}

/// <summary>Ein Netz ohne Netz: beantwortet Adressen aus einer Tabelle und zeichnet die Anfragen auf.</summary>
internal sealed class FalschesUpdateNetz : IUpdateHttp
{
    private readonly Lock _sperre = new();
    private readonly Dictionary<string, Func<UpdateAntwort>> _antworten = [];
    private readonly List<UpdateAnfrage> _anfragen = [];

    public IReadOnlyList<UpdateAnfrage> Anfragen
    {
        get
        {
            lock (_sperre)
                return [.. _anfragen];
        }
    }

    public void Antworten(string adresse, int status, byte[] inhalt, string? etag = null)
    {
        lock (_sperre)
            _antworten[adresse] = () => new UpdateAntwort(status, etag, inhalt);
    }

    public void Scheitern(string adresse, string fehler)
    {
        lock (_sperre)
            _antworten[adresse] = () => throw new UpdateFehler(fehler);
    }

    public Task<UpdateAntwort> AbrufenAsync(UpdateAnfrage anfrage, CancellationToken ct) => Task.FromResult(Beantworten(anfrage));

    public Task<UpdateAntwort> LadenAsync(UpdateAnfrage anfrage, TimeSpan frist, Action<long, long?> fortschritt, CancellationToken ct)
    {
        var antwort = Beantworten(anfrage);
        fortschritt(antwort.Inhalt.LongLength, antwort.Inhalt.LongLength);
        return Task.FromResult(antwort);
    }

    private UpdateAntwort Beantworten(UpdateAnfrage anfrage)
    {
        Func<UpdateAntwort>? antwort;
        lock (_sperre)
        {
            _anfragen.Add(anfrage);
            _antworten.TryGetValue(anfrage.Adresse, out antwort);
        }

        return antwort is null ? throw new UpdateFehler($"keine Antwort für {anfrage.Adresse}") : antwort();
    }
}

/// <summary>Das Betriebssystem als Fälschung: Antworten im Dialog, geöffnete Seiten, gestartete Installer.</summary>
internal sealed class FalschesUpdateSystem : IUpdateSystem
{
    private readonly Lock _sperre = new();

    public bool Installierbar { get; set; } = true;

    public UpdateWahl Wahl { get; set; } = UpdateWahl.Spaeter;

    public int ExitCode { get; set; }

    /// <summary>Was <see cref="Ordner"/> liefert; null: den Download-Ordner.</summary>
    public Func<string, string>? OrdnerWahl { get; set; }

    public List<string> Gefragt { get; } = [];

    public List<string> Seiten { get; } = [];

    public List<(string Msi, string Protokoll, byte[] Daten)> Installationen { get; } = [];

    public int AnzahlInstallationen
    {
        get
        {
            lock (_sperre)
                return Installationen.Count;
        }
    }

    /// <summary>Eine Ausnahme, die der Bestätigungsdialog wirft (etwa ein Fehler beim Aufbau des Fensters).</summary>
    public Exception? BestaetigenFehler { get; set; }

    public Task<UpdateWahl> BestaetigenAsync(UpdateRelease release, string aktuell, bool installierbar, CancellationToken ct)
    {
        lock (_sperre)
            Gefragt.Add(release.Version);
        if (BestaetigenFehler is { } fehler)
            throw fehler;
        return Task.FromResult(Wahl);
    }

    public void SeiteOeffnen(string adresse)
    {
        lock (_sperre)
            Seiten.Add(adresse);
    }

    public string Ordner(string downloads) => OrdnerWahl?.Invoke(downloads) ?? downloads;

    public Task<int> InstallierenAsync(string msi, string protokoll, string sha256, CancellationToken ct)
    {
        var daten = File.ReadAllBytes(msi);
        if (Releases.Hex(daten) != sha256)
            throw new InvalidOperationException("Die Prüfsumme wurde nicht geprüft.");
        lock (_sperre)
            Installationen.Add((msi, protokoll, daten));
        return Task.FromResult(ExitCode);
    }
}

/// <summary>Die Anmeldeinformationsverwaltung mit einem (oder keinem) Token.</summary>
internal sealed class FalscheAnmeldedaten : IAnmeldedaten
{
    public string? Token { get; set; }

    /// <summary>Eine Ausnahme beim Lesen (etwa ein Win32-Fehler der Anmeldeinformationsverwaltung).</summary>
    public Exception? Fehler { get; set; }

    public List<string> Gelesen { get; } = [];

    public string? Lesen(string ziel)
    {
        lock (Gelesen)
            Gelesen.Add(ziel);
        if (Fehler is { } fehler)
            throw fehler;
        return ziel == UpdateQuelle.TokenZiel ? Token : null;
    }

    public bool Vorhanden(string ziel) => Lesen(ziel) is not null;
}
