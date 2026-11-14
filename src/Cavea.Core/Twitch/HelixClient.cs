using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization.Metadata;
using Cavea.Core.Chat;
using Cavea.Core.Einstellungen;
using Cavea.Core.Emotes;
using Cavea.Core.Kanaele;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Twitch;

/// <summary>Helix-API mit dem Zugang des angemeldeten Nutzers.</summary>
/// <remarks>
/// Listen gehen in Blöcken zu 100 an Twitch, Seiten werden über <c>pagination.cursor</c> nachgeladen.
/// Bei 429 wartet der Client bis <c>Ratelimit-Reset</c> (höchstens eine Minute), bei 401 erneuert er das Token einmal,
/// bei 503 wiederholt er einmal, wie Twitch es empfiehlt.
/// </remarks>
internal sealed class HelixClient : IHelixClient
{
    internal const int Blockgroesse = 100;
    internal const int HoechsteRatenlimitVersuche = 3;
    internal static readonly TimeSpan HoechsteRatenlimitWartezeit = TimeSpan.FromMinutes(1);
    internal static readonly TimeSpan WartezeitOhneReset = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan WartezeitDienstFehler = TimeSpan.FromSeconds(1);

    /// <summary>Schutz gegen endloses Blättern, falls Twitch fehlerhafte Cursor liefert.</summary>
    private const int HoechsteSeitenzahl = 500;

    private readonly IHttpClientFactory _httpFabrik;
    private readonly ITwitchAnmeldung _anmeldung;
    private readonly IEinstellungen _einstellungen;
    private readonly TimeProvider _zeit;
    private readonly ILogger<HelixClient> _logger;

    public HelixClient(
        IHttpClientFactory httpFabrik,
        ITwitchAnmeldung anmeldung,
        IEinstellungen einstellungen,
        TimeProvider zeit,
        ILogger<HelixClient> logger)
    {
        _httpFabrik = httpFabrik;
        _anmeldung = anmeldung;
        _einstellungen = einstellungen;
        _zeit = zeit;
        _logger = logger;
    }

    public Task<IReadOnlyList<TwitchNutzer>> NutzerNachLoginAsync(IEnumerable<string> logins, CancellationToken ct) =>
        NutzerAbfragenAsync("login", Bereinigen(logins, kleinschreiben: true), ct);

    public Task<IReadOnlyList<TwitchNutzer>> NutzerNachIdAsync(IEnumerable<string> ids, CancellationToken ct) =>
        NutzerAbfragenAsync("id", Bereinigen(ids, kleinschreiben: false), ct);

    public async Task<IReadOnlyList<LiveStatus>> LiveStatusAsync(IEnumerable<string> kanalIds, CancellationToken ct)
    {
        var ids = Bereinigen(kanalIds, kleinschreiben: false);
        var live = new Dictionary<string, LiveStatus>(StringComparer.Ordinal);
        foreach (var block in ids.Chunk(Blockgroesse))
        {
            var streams = await AlleSeitenAsync(
                $"streams?type=live&first={Blockgroesse}&{Abfrage("user_id", block)}", TwitchJson.Default.HelixSeiteHelixStreamDaten, ct).ConfigureAwait(false);
            foreach (var stream in streams)
            {
                if (string.IsNullOrEmpty(stream.NutzerId))
                    continue;
                live[stream.NutzerId] = new LiveStatus(
                    stream.NutzerId,
                    true,
                    LeerAlsNull(stream.Titel),
                    LeerAlsNull(stream.Kategorie),
                    stream.Zuschauer,
                    stream.GestartetAm,
                    LeerAlsNull(stream.KategorieId),
                    LeerAlsNull(stream.Id));
            }
        }

        return ids.Select(id => live.TryGetValue(id, out var status) ? status : LiveStatus.Offline(id)).ToList();
    }

    public async Task<IReadOnlyList<Kanal>> GefolgteKanaeleAsync(CancellationToken ct)
    {
        var nutzerId = EigeneNutzerId();
        var gefolgt = await AlleSeitenAsync(
            $"channels/followed?user_id={Uri.EscapeDataString(nutzerId)}&first={Blockgroesse}", TwitchJson.Default.HelixSeiteHelixGefolgtDaten, ct).ConfigureAwait(false);
        return gefolgt
            .Where(g => !string.IsNullOrEmpty(g.KanalId) && !string.IsNullOrEmpty(g.KanalLogin))
            .Select(g => new Kanal(g.KanalId!, g.KanalLogin!, string.IsNullOrEmpty(g.KanalName) ? g.KanalLogin! : g.KanalName))
            .ToList();
    }

    public async Task<IReadOnlyList<BadgeSatz>> GlobaleBadgesAsync(CancellationToken ct)
    {
        var seite = await LesenAsync("chat/badges/global", TwitchJson.Default.HelixSeiteHelixBadgeSatzDaten, ct).ConfigureAwait(false);
        return AlsBadgeSaetze(seite.Daten);
    }

    public async Task<IReadOnlyList<BadgeSatz>> KanalBadgesAsync(string kanalId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kanalId);
        var seite = await LesenAsync($"chat/badges?broadcaster_id={Uri.EscapeDataString(kanalId)}", TwitchJson.Default.HelixSeiteHelixBadgeSatzDaten, ct).ConfigureAwait(false);
        return AlsBadgeSaetze(seite.Daten);
    }

    public async Task<IReadOnlyList<Emote>> NutzerEmotesAsync(string? kanalId, CancellationToken ct)
    {
        var pfad = $"chat/emotes/user?user_id={Uri.EscapeDataString(EigeneNutzerId())}";
        if (!string.IsNullOrWhiteSpace(kanalId))
            pfad += $"&broadcaster_id={Uri.EscapeDataString(kanalId)}";

        var emotes = await AlleSeitenAsync(pfad, TwitchJson.Default.HelixSeiteHelixEmoteDaten, ct).ConfigureAwait(false);
        return emotes
            .Where(e => !string.IsNullOrEmpty(e.Id) && !string.IsNullOrEmpty(e.Name))
            .DistinctBy(e => e.Id)
            .Select(e => TwitchEmotes.Erstellen(e.Id!, e.Name!, e.Formate?.Contains("animated", StringComparer.Ordinal) == true))
            .ToList();
    }

    public async Task FluesternAsync(string anNutzerId, string text, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(anNutzerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var pfad = $"whispers?from_user_id={Uri.EscapeDataString(EigeneNutzerId())}&to_user_id={Uri.EscapeDataString(anNutzerId)}";
        var anfrage = new HelixFluesterAnfrage { Nachricht = text };
        using var antwort = await SendenAsync(HttpMethod.Post, pfad, () => JsonContent.Create(anfrage, TwitchJson.Default.HelixFluesterAnfrage), ct).ConfigureAwait(false);
    }

    public async Task EventSubAbonnierenAsync(
        string typ, string version, IReadOnlyDictionary<string, string> bedingung, string sitzungsId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typ);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentNullException.ThrowIfNull(bedingung);
        ArgumentException.ThrowIfNullOrWhiteSpace(sitzungsId);

        var anfrage = new EventSubAboAnfrage
        {
            Typ = typ,
            Version = version,
            Bedingung = bedingung,
            Transport = new EventSubTransport { Methode = "websocket", SitzungsId = sitzungsId },
        };

        try
        {
            using var antwort = await SendenAsync(
                HttpMethod.Post, "eventsub/subscriptions", () => JsonContent.Create(anfrage, TwitchJson.Default.EventSubAboAnfrage), ct).ConfigureAwait(false);
        }
        catch (HelixFehler ex) when (ex.StatusCode == (int)HttpStatusCode.Conflict)
        {
            // Das Abonnement besteht für diese Sitzung schon; das Ziel ist erreicht.
            _logger.LogDebug("EventSub-Abonnement {Typ} besteht bereits.", typ);
        }
    }

    private async Task<IReadOnlyList<TwitchNutzer>> NutzerAbfragenAsync(string parameter, List<string> werte, CancellationToken ct)
    {
        var nutzer = new List<TwitchNutzer>(werte.Count);
        foreach (var block in werte.Chunk(Blockgroesse))
        {
            var seite = await LesenAsync($"users?{Abfrage(parameter, block)}", TwitchJson.Default.HelixSeiteHelixNutzerDaten, ct).ConfigureAwait(false);
            foreach (var daten in seite.Daten ?? [])
            {
                if (string.IsNullOrEmpty(daten.Id) || string.IsNullOrEmpty(daten.Login))
                    continue;
                nutzer.Add(new TwitchNutzer(
                    daten.Id,
                    daten.Login,
                    string.IsNullOrEmpty(daten.Anzeigename) ? daten.Login : daten.Anzeigename,
                    Uri.TryCreate(daten.Profilbild, UriKind.Absolute, out var bild) ? bild : null,
                    daten.ErstelltAm ?? DateTimeOffset.MinValue,
                    LeerAlsNull(daten.Beschreibung),
                    LeerAlsNull(daten.KanalTyp)));
            }
        }

        return nutzer;
    }

    private static List<BadgeSatz> AlsBadgeSaetze(IReadOnlyList<HelixBadgeSatzDaten>? saetze)
    {
        var ergebnis = new List<BadgeSatz>();
        foreach (var satz in saetze ?? [])
        {
            if (string.IsNullOrEmpty(satz.SatzId))
                continue;

            var versionen = new List<BadgeVersion>();
            foreach (var version in satz.Versionen ?? [])
            {
                if (string.IsNullOrEmpty(version.Id)
                    || !Uri.TryCreate(version.Bild1x, UriKind.Absolute, out var bild1x)
                    || !Uri.TryCreate(version.Bild2x, UriKind.Absolute, out var bild2x)
                    || !Uri.TryCreate(version.Bild4x, UriKind.Absolute, out var bild4x))
                {
                    continue;
                }

                versionen.Add(new BadgeVersion(version.Id, string.IsNullOrEmpty(version.Titel) ? satz.SatzId : version.Titel, bild1x, bild2x, bild4x));
            }

            ergebnis.Add(new BadgeSatz(satz.SatzId, versionen));
        }

        return ergebnis;
    }

    /// <summary>Liest alle Seiten einer Helix-Liste.</summary>
    private async Task<List<T>> AlleSeitenAsync<T>(string pfad, JsonTypeInfo<HelixSeite<T>> typ, CancellationToken ct)
    {
        var ergebnis = new List<T>();
        string? cursor = null;
        for (var seitenzahl = 0; seitenzahl < HoechsteSeitenzahl; seitenzahl++)
        {
            var adresse = cursor is null ? pfad : $"{pfad}{(pfad.Contains('?', StringComparison.Ordinal) ? '&' : '?')}after={Uri.EscapeDataString(cursor)}";
            var seite = await LesenAsync(adresse, typ, ct).ConfigureAwait(false);
            if (seite.Daten is { } daten)
                ergebnis.AddRange(daten);

            var naechster = seite.Seitenzeiger?.Cursor;
            if (string.IsNullOrEmpty(naechster) || string.Equals(naechster, cursor, StringComparison.Ordinal))
                return ergebnis;
            cursor = naechster;
        }

        _logger.LogWarning("Helix-Liste {Pfad} nach {Seiten} Seiten abgebrochen.", Pfad(pfad), HoechsteSeitenzahl);
        return ergebnis;
    }

    private async Task<T> LesenAsync<T>(string pfad, JsonTypeInfo<T> typ, CancellationToken ct)
    {
        using var antwort = await SendenAsync(HttpMethod.Get, pfad, inhalt: null, ct).ConfigureAwait(false);
        try
        {
            return await TwitchHttp.LesenAsync(antwort, typ, ct).ConfigureAwait(false);
        }
        catch (TwitchFehler ex)
        {
            throw new HelixFehler((int)antwort.StatusCode, ex.Message, ex);
        }
    }

    /// <summary>Sendet eine Anfrage mit Client-Id und Bearer-Token und behandelt 401, 429 und 503.</summary>
    /// <returns>Eine erfolgreiche Antwort; der Aufrufer gibt sie frei.</returns>
    private async Task<HttpResponseMessage> SendenAsync(HttpMethod methode, string pfad, Func<HttpContent>? inhalt, CancellationToken ct)
    {
        var clientId = ClientId();
        var token = await TokenAsync(() => _anmeldung.GueltigesTokenAsync(ct)).ConfigureAwait(false);
        var tokenErneuert = false;
        var ratenlimitVersuche = 0;
        var dienstFehlerWiederholt = false;
        var client = _httpFabrik.CreateClient(TwitchEndpunkte.HelixClient);

        while (true)
        {
            using var anfrage = new HttpRequestMessage(methode, new Uri(TwitchEndpunkte.Helix, pfad)) { Content = inhalt?.Invoke() };
            anfrage.Headers.Add("Client-Id", clientId);
            anfrage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            HttpResponseMessage antwort;
            try
            {
                antwort = await client.SendAsync(anfrage, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new HelixFehler(0, "Twitch ist gerade nicht erreichbar. Bitte die Internetverbindung prüfen.", ex);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new HelixFehler(0, "Twitch hat nicht rechtzeitig geantwortet. Bitte später erneut versuchen.", ex);
            }

            if (antwort.IsSuccessStatusCode)
                return antwort;

            switch (antwort.StatusCode)
            {
                case HttpStatusCode.Unauthorized when !tokenErneuert:
                    antwort.Dispose();
                    tokenErneuert = true;
                    _logger.LogInformation("Helix {Pfad}: Token abgelehnt, es wird erneuert.", Pfad(pfad));
                    var abgelehnt = token;
                    token = await TokenAsync(() => _anmeldung.ErneuernNachAblehnungAsync(abgelehnt, ct)).ConfigureAwait(false);
                    continue;

                case HttpStatusCode.TooManyRequests when ratenlimitVersuche < HoechsteRatenlimitVersuche
                                                         && RatenlimitWartezeit(antwort) is { } wartezeit:
                    antwort.Dispose();
                    ratenlimitVersuche++;
                    _logger.LogWarning("Helix-Ratenlimit erreicht; neuer Versuch in {Sekunden:0.0} s.", wartezeit.TotalSeconds);
                    await Task.Delay(wartezeit, _zeit, ct).ConfigureAwait(false);
                    continue;

                case HttpStatusCode.ServiceUnavailable when !dienstFehlerWiederholt:
                    antwort.Dispose();
                    dienstFehlerWiederholt = true;
                    await Task.Delay(WartezeitDienstFehler, _zeit, ct).ConfigureAwait(false);
                    continue;
            }

            using (antwort)
            {
                var fehler = await FehlerAusAntwortAsync(antwort, ct).ConfigureAwait(false);
                _logger.LogWarning("Helix {Methode} {Pfad} scheiterte mit HTTP {Status}.", methode, Pfad(pfad), fehler.StatusCode);
                throw fehler;
            }
        }
    }

    /// <summary>Holt ein Token; scheitert es nur am Netz, wird daraus ein <see cref="HelixFehler"/> wie bei jeder anderen Anfrage.</summary>
    private static async Task<string> TokenAsync(Func<Task<string>> holen)
    {
        try
        {
            return await holen().ConfigureAwait(false);
        }
        catch (TwitchFehler ex) when (ex is not (TwitchAnmeldeFehler or TwitchKonfigurationsFehler or HelixFehler))
        {
            throw new HelixFehler(0, ex.Message, ex);
        }
    }

    /// <returns>Wartezeit bis zum Zurücksetzen des Ratenlimits; null, wenn sie das Höchstmaß übersteigt.</returns>
    private TimeSpan? RatenlimitWartezeit(HttpResponseMessage antwort)
    {
        if (!antwort.Headers.TryGetValues("Ratelimit-Reset", out var werte)
            || !long.TryParse(werte.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var reset))
        {
            return WartezeitOhneReset;
        }

        var wartezeit = DateTimeOffset.FromUnixTimeSeconds(reset) - _zeit.GetUtcNow();
        if (wartezeit < TimeSpan.Zero)
            return TimeSpan.Zero;
        return wartezeit <= HoechsteRatenlimitWartezeit ? wartezeit : null;
    }

    private static async Task<HelixFehler> FehlerAusAntwortAsync(HttpResponseMessage antwort, CancellationToken ct)
    {
        var status = (int)antwort.StatusCode;
        var meldung = TwitchHttp.Meldung(await TwitchHttp.FehlerLesenAsync(antwort, ct).ConfigureAwait(false));
        var text = antwort.StatusCode switch
        {
            HttpStatusCode.BadRequest => "Twitch hat die Anfrage als ungültig abgelehnt.",
            HttpStatusCode.Unauthorized => "Twitch hat den Zugriff verweigert. Möglicherweise fehlt eine Berechtigung; bitte neu anmelden.",
            HttpStatusCode.Forbidden => "Twitch erlaubt diese Aktion für dieses Konto nicht.",
            HttpStatusCode.NotFound => "Twitch kennt das Angefragte nicht.",
            HttpStatusCode.Conflict => "Das besteht bei Twitch bereits.",
            HttpStatusCode.TooManyRequests => "Zu viele Anfragen an Twitch. Bitte kurz warten und erneut versuchen.",
            _ when status >= 500 => "Twitch hat einen Serverfehler gemeldet. Bitte später erneut versuchen.",
            _ => $"Unerwartete Antwort von Twitch (HTTP {status}).",
        };

        return new HelixFehler(status, meldung.Length > 0 ? $"{text} ({meldung})" : text);
    }

    private string ClientId()
    {
        var clientId = _einstellungen.Aktuell.TwitchClientId;
        if (string.IsNullOrWhiteSpace(clientId))
            throw new TwitchKonfigurationsFehler("Keine Twitch-Client-ID eingestellt. Bitte in den Einstellungen eintragen.");
        return clientId.Trim();
    }

    private string EigeneNutzerId() =>
        _anmeldung.Zugang?.NutzerId ?? throw new TwitchAnmeldeFehler("Nicht bei Twitch angemeldet.");

    /// <summary>Entfernt Leeres und Doppeltes, behält die Reihenfolge.</summary>
    private static List<string> Bereinigen(IEnumerable<string> werte, bool kleinschreiben)
    {
        ArgumentNullException.ThrowIfNull(werte);
        return werte
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Select(w => kleinschreiben ? w.Trim().ToLowerInvariant() : w.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static string Abfrage(string name, IEnumerable<string> werte) =>
        string.Join('&', werte.Select(w => $"{name}={Uri.EscapeDataString(w)}"));

    /// <summary>Pfad ohne Abfrageteil fürs Protokoll.</summary>
    private static string Pfad(string pfad)
    {
        var fragezeichen = pfad.IndexOf('?', StringComparison.Ordinal);
        return fragezeichen < 0 ? pfad : pfad[..fragezeichen];
    }

    private static string? LeerAlsNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
