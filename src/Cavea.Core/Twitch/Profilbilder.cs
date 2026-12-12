using Cavea.Core.Gemeinsam;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Twitch;

/// <summary>
/// Adressen der Profilbilder von Twitch-Kanälen (Helix <c>users</c>, Feld <c>profile_image_url</c>), gemeinsam für
/// Seitenleiste und Yamtrack: Jeder Kanal wird je Sitzung höchstens einmal erfolgreich nachgeschlagen.
/// </summary>
/// <remarks>Threadsicher. Die Bilder selbst lädt und speichert die Oberfläche über ihren Bildcache.</remarks>
public interface IProfilbilder
{
    /// <summary>Adresse des Profilbilds; null, solange der Kanal nicht nachgeschlagen ist oder Twitch keine liefert.</summary>
    Uri? Adresse(string kanalId);

    /// <summary>Ob der Kanal schon nachgeschlagen wurde, auch wenn Twitch keine Adresse geliefert hat.</summary>
    bool Kennt(string kanalId);

    /// <summary>
    /// Schlägt die noch unbekannten Kanäle im Hintergrund nach (höchstens 100 je Anfrage) und kehrt sofort zurück.
    /// Ohne Anmeldung und in den fünf Minuten nach einem Fehler geschieht nichts; Fehler landen nur im Log.
    /// </summary>
    void Anfordern(IEnumerable<string> kanalIds);

    /// <summary>Nach einer Abfrage, die neue Adressen gebracht hat; kommt auf einem Pool-Thread.</summary>
    event EventHandler? Geaendert;
}

/// <summary>Merkt sich die Adressen für die Laufzeit der App und lädt nur fehlende nach.</summary>
internal sealed class Profilbilder : IProfilbilder, IAsyncDisposable
{
    /// <summary>Nach einer gescheiterten Abfrage wird so lange nicht erneut gefragt.</summary>
    internal static readonly TimeSpan Pause = TimeSpan.FromMinutes(5);

    private readonly IHelixClient _helix;
    private readonly ITwitchAnmeldung _anmeldung;
    private readonly TimeProvider _zeit;
    private readonly ILogger<Profilbilder> _logger;
    private readonly Lock _sperre = new();
    private readonly Dictionary<string, Uri?> _adressen = new(StringComparer.Ordinal);
    private readonly HashSet<string> _inArbeit = new(StringComparer.Ordinal);
    private readonly List<Task> _laufend = [];
    private readonly CancellationTokenSource _abbruch = new();
    private DateTimeOffset _pauseBis = DateTimeOffset.MinValue;
    private bool _entsorgt;

    public Profilbilder(IHelixClient helix, ITwitchAnmeldung anmeldung, TimeProvider zeit, ILogger<Profilbilder> logger)
    {
        _helix = helix;
        _anmeldung = anmeldung;
        _zeit = zeit;
        _logger = logger;
    }

    public event EventHandler? Geaendert;

    public Uri? Adresse(string kanalId)
    {
        lock (_sperre)
            return _adressen.GetValueOrDefault(kanalId);
    }

    public bool Kennt(string kanalId)
    {
        lock (_sperre)
            return _adressen.ContainsKey(kanalId);
    }

    public void Anfordern(IEnumerable<string> kanalIds) => _ = AnfordernAsync(kanalIds);

    /// <summary>Wie <see cref="Anfordern"/>; die Aufgabe endet, wenn die angestoßene Abfrage durch ist.</summary>
    internal Task AnfordernAsync(IEnumerable<string> kanalIds)
    {
        ArgumentNullException.ThrowIfNull(kanalIds);
        if (_anmeldung.Zustand != AnmeldeZustand.Angemeldet)
            return Task.CompletedTask;

        lock (_sperre)
        {
            if (_entsorgt || _zeit.GetUtcNow() < _pauseBis)
                return Task.CompletedTask;

            var fehlend = kanalIds
                .Where(id => !string.IsNullOrEmpty(id) && !_adressen.ContainsKey(id) && !_inArbeit.Contains(id))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (fehlend.Count == 0)
                return Task.CompletedTask;

            _inArbeit.UnionWith(fehlend);
            var ct = _abbruch.Token;
            var aufgabe = Task.Run(() => LadenAsync(fehlend, ct), CancellationToken.None);
            _laufend.RemoveAll(t => t.IsCompleted);
            _laufend.Add(aufgabe);
            return aufgabe;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task[] laufend;
        lock (_sperre)
        {
            if (_entsorgt)
                return;
            _entsorgt = true;
            laufend = [.. _laufend];
        }

        await _abbruch.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(laufend).ConfigureAwait(false);
        _abbruch.Dispose();
    }

    private async Task LadenAsync(List<string> kanalIds, CancellationToken ct)
    {
        var neu = false;
        try
        {
            // Eigene Blöcke statt einer langen Liste: Was schon geladen ist, bleibt, wenn ein späterer Block scheitert.
            foreach (var block in kanalIds.Chunk(HelixClient.Blockgroesse))
            {
                var nutzer = await _helix.NutzerNachIdAsync(block, ct).ConfigureAwait(false);
                lock (_sperre)
                {
                    foreach (var id in block)
                    {
                        var adresse = nutzer.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.Ordinal))?.Profilbild;
                        _adressen[id] = adresse;
                        _inArbeit.Remove(id);
                        neu |= adresse is not null;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // Kein Netz, Twitch gestört, Zeitlimit oder unerwartete Antwort: Die Oberfläche zeigt weiter den
            // Anfangsbuchstaben. Bewusst alles abfangen, damit die Pause greift und das Herunterfahren nicht scheitert.
            _logger.LogDebug(ex, "Profilbilder ließen sich nicht laden; neuer Versuch frühestens in {Pause}.", Pause);
            lock (_sperre)
                _pauseBis = _zeit.GetUtcNow() + Pause;
        }
        finally
        {
            lock (_sperre)
                _inArbeit.ExceptWith(kanalIds);
        }

        if (neu)
            Ereignisse.Ausloesen(Geaendert, this, _logger);
    }
}
