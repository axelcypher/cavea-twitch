using System.Collections.Concurrent;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Cavea.App.Infrastruktur;
using Cavea.Core.Ablage;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Bilder;

/// <summary>Bilder für Emotes, Badges und Profilbilder, geteilt über die ganze App.</summary>
public interface IBildCache
{
    /// <summary>
    /// Liefert den gemeinsamen Eintrag für die Adresse. Geladen wird erst, wenn ihn jemand anzeigt
    /// (<see cref="BildEintrag.Abonnieren"/>). Nur auf dem UI-Thread aufrufen.
    /// </summary>
    BildEintrag Holen(Uri adresse);
}

/// <summary>
/// Bildcache mit Speicher-LRU und Platten-Cache. Lädt über <see cref="IHttpClientFactory"/>, dekodiert im
/// Hintergrund, friert Bitmaps ein und fasst gleichzeitige Anfragen derselben Adresse zusammen.
/// </summary>
public sealed class BildCache : IBildCache, IDisposable
{
    /// <summary>Name des HttpClients für Bilder.</summary>
    public const string HttpClientName = "Cavea.Bilder";

    /// <summary>Größere Antworten werden verworfen.</summary>
    public const long MaxDownloadBytes = 16L * 1024 * 1024;

    /// <summary>Höchstens so viele Downloads gleichzeitig.</summary>
    public const int MaxGleichzeitigeDownloads = 6;

    /// <summary>Speicherbudget der dekodierten Bilder im LRU.</summary>
    public const long SpeicherBudget = 192L * 1024 * 1024;

    /// <summary>Höchstzahl der Einträge im Speicher-LRU.</summary>
    public const int MaxEintraegeImSpeicher = 2000;

    /// <summary>Dateien im Platten-Cache, die so lange nicht benutzt wurden, werden beim Aufräumen gelöscht.</summary>
    public static readonly TimeSpan PlattenAufbewahrung = TimeSpan.FromDays(30);

    /// <summary>Fehlgeschlagene Adressen werden frühestens nach dieser Zeit erneut versucht.</summary>
    public static readonly TimeSpan FehlerSperre = TimeSpan.FromMinutes(5);

    /// <summary>Höchstens so viele Fehlschläge merkt sich der Cache für <see cref="FehlerSperre"/>.</summary>
    public const int MaxGemerkteFehler = 1000;

    private readonly IHttpClientFactory _httpFabrik;
    private readonly string _plattenOrdner;
    private readonly AnimationsTakt _takt;
    private readonly IUiThread _ui;
    private readonly TimeProvider _zeit;
    private readonly ILogger<BildCache> _logger;
    private readonly Lock _sperre = new();
    private readonly LruSpeicher<Uri, BildEintrag> _speicher;
    private readonly Dictionary<Uri, DateTimeOffset> _fehler = [];
    private readonly ConcurrentDictionary<Uri, Lazy<Task<BildDaten?>>> _laufend = new();
    private readonly SemaphoreSlim _downloads = new(MaxGleichzeitigeDownloads, MaxGleichzeitigeDownloads);
    private readonly CancellationTokenSource _abbruch = new();
    private int _entsorgt;

    /// <summary>Erzeugt den Cache; der Platten-Cache liegt unter <see cref="CaveaPfade.CacheOrdner"/>.</summary>
    public BildCache(IHttpClientFactory httpFabrik, CaveaPfade pfade, AnimationsTakt takt, IUiThread ui, TimeProvider zeit, ILogger<BildCache> logger)
        : this(httpFabrik, pfade, takt, ui, zeit, logger, MaxEintraegeImSpeicher)
    {
    }

    internal BildCache(IHttpClientFactory httpFabrik, CaveaPfade pfade, AnimationsTakt takt, IUiThread ui, TimeProvider zeit, ILogger<BildCache> logger, int maxEintraege)
    {
        ArgumentNullException.ThrowIfNull(pfade);
        _httpFabrik = httpFabrik;
        _plattenOrdner = pfade.CacheOrdner;
        _takt = takt;
        _ui = ui;
        _zeit = zeit;
        _logger = logger;
        _speicher = new LruSpeicher<Uri, BildEintrag>(maxEintraege, SpeicherBudget, e => e.GeschaetzteBytes + 512);
    }


    /// <summary>Zahl der Einträge im Speicher-LRU.</summary>
    public int AnzahlImSpeicher
    {
        get
        {
            lock (_sperre)
                return _speicher.Anzahl;
        }
    }

    /// <inheritdoc />
    public BildEintrag Holen(Uri adresse)
    {
        ArgumentNullException.ThrowIfNull(adresse);
        lock (_sperre)
        {
            if (_speicher.TryGet(adresse, out var vorhanden) && !SollNeuVersuchen(adresse, vorhanden))
                return vorhanden;

            var eintrag = new BildEintrag(adresse, LadenAnstossen, _takt);
            _speicher.Setzen(adresse, eintrag);
            return eintrag;
        }
    }

    /// <summary>Löscht lange nicht benutzte Dateien aus dem Platten-Cache.</summary>
    /// <remarks>Fehler beim Aufräumen werden nur protokolliert; der Cache funktioniert auch ohne.</remarks>
    public Task AufraeumenAsync() => Task.Run(() =>
    {
        if (!Directory.Exists(_plattenOrdner))
            return;

        var grenze = _zeit.GetUtcNow() - PlattenAufbewahrung;
        var geloescht = 0;
        try
        {
            foreach (var datei in new DirectoryInfo(_plattenOrdner).EnumerateFiles())
            {
                try
                {
                    if (datei.LastWriteTimeUtc < grenze.UtcDateTime || datei.Name.EndsWith(".tmp", StringComparison.Ordinal))
                    {
                        datei.Delete();
                        geloescht++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.LogDebug(ex, "Cache-Datei {Datei} ließ sich nicht löschen.", datei.Name);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Bild-Cache ließ sich nicht aufräumen.");
        }

        if (geloescht > 0)
            _logger.LogInformation("{Anzahl} alte Dateien aus dem Bild-Cache gelöscht.", geloescht);
    });

    /// <inheritdoc />
    public void Dispose()
    {
        // Der Container kann denselben Cache über BildCache und IBildCache zweimal freigeben.
        if (Interlocked.Exchange(ref _entsorgt, 1) != 0)
            return;

        // Die Semaphore bleibt bestehen: laufende Downloads geben sie nach dem Abbruch noch frei.
        _abbruch.Cancel();
        _abbruch.Dispose();
    }

    /// <summary>Pfad im Platten-Cache für eine Adresse (Hash, damit beliebige Adressen gültige Dateinamen ergeben).</summary>
    internal string PlattenPfad(Uri adresse) =>
        Path.Combine(_plattenOrdner, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(adresse.AbsoluteUri))));

    /// <summary>Zahl der gemerkten Fehlschläge (für Tests).</summary>
    internal int AnzahlFehler
    {
        get
        {
            lock (_sperre)
                return _fehler.Count;
        }
    }

    private bool SollNeuVersuchen(Uri adresse, BildEintrag vorhanden) =>
        vorhanden.Zustand == BildZustand.Fehlgeschlagen
        && (!_fehler.TryGetValue(adresse, out var seit) || _zeit.GetUtcNow() - seit >= FehlerSperre);

    // Unter _sperre aufrufen. Die Liste bleibt begrenzt: Abgelaufene Sperren fallen weg, notfalls die ältesten.
    private void FehlerMerken(Uri adresse)
    {
        var jetzt = _zeit.GetUtcNow();
        _fehler[adresse] = jetzt;
        if (_fehler.Count <= MaxGemerkteFehler)
            return;

        foreach (var abgelaufen in _fehler.Where(f => jetzt - f.Value >= FehlerSperre).Select(f => f.Key).ToList())
            _fehler.Remove(abgelaufen);

        var ueberschuss = _fehler.Count - MaxGemerkteFehler;
        if (ueberschuss > 0)
        {
            foreach (var aelteste in _fehler.OrderBy(f => f.Value).Take(ueberschuss).Select(f => f.Key).ToList())
                _fehler.Remove(aelteste);
        }
    }

    private void LadenAnstossen(BildEintrag eintrag)
    {
        DatenHolenAsync(eintrag.Adresse).ContinueWith(
            aufgabe =>
            {
                if (aufgabe.IsFaulted)
                    _logger.LogDebug(aufgabe.Exception, "Laden von {Adresse} abgebrochen.", eintrag.Adresse);

                var daten = aufgabe.Status == TaskStatus.RanToCompletion ? aufgabe.Result : null;
                _ui.Ausfuehren(() => Uebernehmen(eintrag, daten));
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void Uebernehmen(BildEintrag eintrag, BildDaten? daten)
    {
        lock (_sperre)
        {
            if (daten is null)
                FehlerMerken(eintrag.Adresse);
            else
                _fehler.Remove(eintrag.Adresse);
        }

        eintrag.Setzen(daten);

        lock (_sperre)
            _speicher.KostenAktualisieren(eintrag.Adresse);
    }

    private Task<BildDaten?> DatenHolenAsync(Uri adresse)
    {
        var laufend = _laufend.GetOrAdd(adresse, a => new Lazy<Task<BildDaten?>>(() => LadenUndDekodierenAsync(a)));
        var aufgabe = laufend.Value;
        aufgabe.ContinueWith(
            _ => _laufend.TryRemove(new KeyValuePair<Uri, Lazy<Task<BildDaten?>>>(adresse, laufend)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return aufgabe;
    }

    private async Task<BildDaten?> LadenUndDekodierenAsync(Uri adresse)
    {
        CancellationToken ct;
        try
        {
            ct = _abbruch.Token;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }

        var pfad = PlattenPfad(adresse);
        try
        {
            var (bytes, vonPlatte) = (await PlatteLesenAsync(pfad, ct), true);
            if (bytes is null)
            {
                (bytes, vonPlatte) = (await HerunterladenAsync(adresse, ct), false);
                if (bytes is null)
                    return null;
            }

            BildDaten daten;
            try
            {
                daten = await Task.Run(() => BildDekodierer.Dekodieren(bytes), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Bild {Adresse} ließ sich nicht dekodieren.", adresse);
                if (vonPlatte)
                    DateiLoeschen(pfad);
                return null;
            }

            if (!vonPlatte)
                await PlatteSchreibenAsync(pfad, bytes, ct);

            return daten;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Bild {Adresse} ließ sich nicht laden.", adresse);
            return null;
        }
    }

    private async Task<byte[]?> HerunterladenAsync(Uri adresse, CancellationToken ct)
    {
        if (!SystemBrowser.IstWebadresse(adresse))
            return null;

        await _downloads.WaitAsync(ct);
        try
        {
            var client = _httpFabrik.CreateClient(HttpClientName);
            using var antwort = await client.GetAsync(adresse, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!antwort.IsSuccessStatusCode)
            {
                _logger.LogDebug("Bild {Adresse} lieferte HTTP {Status}.", adresse, (int)antwort.StatusCode);
                return null;
            }

            if (antwort.Content.Headers.ContentLength > MaxDownloadBytes)
                return null;

            await using var quelle = await antwort.Content.ReadAsStreamAsync(ct);
            using var ziel = new MemoryStream();
            var puffer = new byte[81920];
            int gelesen;
            while ((gelesen = await quelle.ReadAsync(puffer, ct)) > 0)
            {
                if (ziel.Length + gelesen > MaxDownloadBytes)
                    return null;
                ziel.Write(puffer, 0, gelesen);
            }

            return ziel.ToArray();
        }
        finally
        {
            _downloads.Release();
        }
    }

    private async Task<byte[]?> PlatteLesenAsync(string pfad, CancellationToken ct)
    {
        if (!File.Exists(pfad))
            return null;

        try
        {
            var bytes = await File.ReadAllBytesAsync(pfad, ct);

            // Genutzte Dateien bleiben beim Aufräumen erhalten.
            File.SetLastWriteTimeUtc(pfad, _zeit.GetUtcNow().UtcDateTime);
            return bytes;
        }
        catch (IOException ex)
        {
            _logger.LogDebug(ex, "Cache-Datei {Pfad} ist nicht lesbar.", pfad);
            return null;
        }
    }

    private async Task PlatteSchreibenAsync(string pfad, byte[] bytes, CancellationToken ct)
    {
        try
        {
            await AtomareDatei.SchreibenAsync(pfad, bytes, _logger, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Bild ließ sich nicht im Platten-Cache ablegen.");
        }
    }

    private void DateiLoeschen(string pfad)
    {
        try
        {
            File.Delete(pfad);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Datei {Pfad} ließ sich nicht löschen.", pfad);
        }
    }
}
