using System.Net;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Emotes;

/// <summary>
/// Gemeinsamer Ablauf der Emote-Anbieter: abrufen, umwandeln, kurz zwischenspeichern. Ausfälle ergeben eine leere
/// Liste und eine Warnung im Protokoll, ein unbekannter Kanal (HTTP 404) eine leere Liste.
/// </summary>
internal abstract class EmoteAnbieterBasis : IEmoteAnbieter
{
    /// <summary>So lange gilt ein Ergebnis; mehrere Chat-Tabs desselben Kanals laden so nur einmal.</summary>
    internal static readonly TimeSpan Cachedauer = TimeSpan.FromMinutes(5);

    private readonly IHttpClientFactory _httpFabrik;
    private readonly TimeProvider _zeit;
    private readonly ILogger _logger;
    private readonly Lock _sperre = new();
    /// <summary>Zwischenspeicher mit monotonem Ladezeitpunkt, damit Sprünge der Systemuhr die Cachedauer nicht verfälschen.</summary>
    private readonly Dictionary<string, (IReadOnlyList<Emote> Emotes, long GeladenUm)> _cache = new(StringComparer.Ordinal);

    protected EmoteAnbieterBasis(IHttpClientFactory httpFabrik, TimeProvider zeit, ILogger logger)
    {
        _httpFabrik = httpFabrik;
        _zeit = zeit;
        _logger = logger;
    }

    public abstract EmoteQuelle Quelle { get; }

    /// <summary>Name des Anbieters fürs Protokoll, etwa „7TV“.</summary>
    protected abstract string Anbietername { get; }

    protected abstract Uri GlobaleAdresse { get; }

    protected abstract Uri KanalAdresse(string kanalId);

    /// <exception cref="System.Text.Json.JsonException">Bei unerwartetem Format.</exception>
    protected abstract IReadOnlyList<Emote> GlobaleLesen(byte[] json);

    /// <exception cref="System.Text.Json.JsonException">Bei unerwartetem Format.</exception>
    protected abstract IReadOnlyList<Emote> KanalLesen(byte[] json);

    public Task<IReadOnlyList<Emote>> GlobaleAsync(CancellationToken ct) => LadenAsync("global", GlobaleAdresse, GlobaleLesen, ct);

    public Task<IReadOnlyList<Emote>> KanalAsync(string kanalId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kanalId);
        return LadenAsync($"kanal:{kanalId}", KanalAdresse(kanalId), KanalLesen, ct);
    }

    /// <summary>Macht eine protokollrelative Adresse („//cdn…“) absolut; null bei allem, was nicht https ist.</summary>
    protected static Uri? Https(string? adresse)
    {
        if (string.IsNullOrWhiteSpace(adresse))
            return null;
        if (adresse.StartsWith("//", StringComparison.Ordinal))
            adresse = "https:" + adresse;
        return Uri.TryCreate(adresse, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null;
    }

    private async Task<IReadOnlyList<Emote>> LadenAsync(string schluessel, Uri adresse, Func<byte[], IReadOnlyList<Emote>> lesen, CancellationToken ct)
    {
        lock (_sperre)
        {
            if (_cache.TryGetValue(schluessel, out var eintrag) && _zeit.GetElapsedTime(eintrag.GeladenUm) < Cachedauer)
                return eintrag.Emotes;
        }

        try
        {
            IReadOnlyList<Emote> emotes;
            using (var antwort = await _httpFabrik.CreateClient(TwitchEndpunkte.EmoteClient).GetAsync(adresse, ct).ConfigureAwait(false))
            {
                if (antwort.StatusCode == HttpStatusCode.NotFound)
                {
                    // Der Anbieter kennt den Kanal nicht; das ist kein Fehler.
                    emotes = [];
                }
                else
                {
                    antwort.EnsureSuccessStatusCode();
                    emotes = lesen(await antwort.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
                }
            }

            Merken(schluessel, emotes);
            return emotes;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "{Anbieter}-Emotes ({Was}) konnten nicht geladen werden.", Anbietername, schluessel);
            return [];
        }
    }

    private void Merken(string schluessel, IReadOnlyList<Emote> emotes)
    {
        var jetzt = _zeit.GetTimestamp();
        lock (_sperre)
        {
            foreach (var abgelaufen in _cache.Where(e => _zeit.GetElapsedTime(e.Value.GeladenUm, jetzt) >= Cachedauer).Select(e => e.Key).ToList())
                _cache.Remove(abgelaufen);
            _cache[schluessel] = (emotes, jetzt);
        }
    }
}
