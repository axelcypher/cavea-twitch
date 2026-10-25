using System.Net;
using System.Net.Http.Headers;
using Cavea.Core.Einstellungen;
using Cavea.Core.Gemeinsam;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Twitch;

/// <summary>
/// Anmeldung per Device-Code-Flow für öffentliche Clients samt Erneuerung, stündlicher Prüfung und Widerruf.
/// </summary>
/// <remarks>
/// Alles, was den Zugang verändert, läuft nacheinander über <see cref="_erneuerungsSperre"/>: Bei öffentlichen Clients
/// ist jedes Aktualisierungstoken nur einmal gültig, zwei gleichzeitige Erneuerungen würden sich gegenseitig entwerten.
/// <see cref="ZugangGeaendert"/> kommt erst nach dem Freigeben der Sperre, damit Empfänger gefahrlos zurückrufen können.
/// </remarks>
internal sealed class TwitchAnmeldung : ITwitchAnmeldung, IAsyncDisposable
{
    /// <summary>So lange vor dem Ablauf erneuert <see cref="GueltigesTokenAsync"/> vorsorglich.</summary>
    internal static readonly TimeSpan Vorlauf = TimeSpan.FromMinutes(5);

    /// <summary>Twitch verlangt, das Token beim Start und danach stündlich zu prüfen.</summary>
    internal static readonly TimeSpan Pruefintervall = TimeSpan.FromHours(1);

    internal static readonly TimeSpan PruefintervallNachFehler = TimeSpan.FromMinutes(1);

    /// <summary>Zuschlag auf das Abfrageintervall bei <c>slow_down</c> (RFC 8628, Abschnitt 3.5).</summary>
    internal static readonly TimeSpan Verlangsamung = TimeSpan.FromSeconds(5);

    /// <summary>So oft wird das Profil nach der Geräteanmeldung versucht, bevor das Token verworfen wird.</summary>
    internal const int ProfilVersuche = 3;

    /// <summary>Abstand vor dem n-ten Wiederholen des Profils: n mal dieser Wert.</summary>
    internal static readonly TimeSpan ProfilWiederholungsabstand = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan MindestAbfrageintervall = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StandardGueltigkeitGeraetecode = TimeSpan.FromMinutes(30);

    private const string AbgelaufenMeldung = "Die Twitch-Anmeldung ist abgelaufen. Bitte neu anmelden.";
    private const string NichtAngemeldetMeldung = "Nicht bei Twitch angemeldet.";

    private readonly IHttpClientFactory _httpFabrik;
    private readonly IEinstellungen _einstellungen;
    private readonly IZugangsSpeicher _speicher;
    private readonly TimeProvider _zeit;
    private readonly ILogger<TwitchAnmeldung> _logger;
    private readonly Lock _sperre = new();
    private readonly SemaphoreSlim _erneuerungsSperre = new(1, 1);

    private TwitchZugang? _zugang;
    private AnmeldeZustand _zustand = AnmeldeZustand.Abgemeldet;
    private bool _ereignisAusstehend;
    private CancellationTokenSource? _pruefAbbruch;
    private Task _pruefung = Task.CompletedTask;
    private bool _verworfen;

    public TwitchAnmeldung(
        IHttpClientFactory httpFabrik,
        IEinstellungen einstellungen,
        IZugangsSpeicher speicher,
        TimeProvider zeit,
        ILogger<TwitchAnmeldung> logger)
    {
        _httpFabrik = httpFabrik;
        _einstellungen = einstellungen;
        _speicher = speicher;
        _zeit = zeit;
        _logger = logger;
    }

    public AnmeldeZustand Zustand
    {
        get
        {
            lock (_sperre)
                return _zustand;
        }
    }

    public TwitchZugang? Zugang
    {
        get
        {
            lock (_sperre)
                return _zugang;
        }
    }

    public event EventHandler? ZugangGeaendert;

    /// <remarks>
    /// Ist Twitch nicht erreichbar, wird der gespeicherte Zugang ungeprüft übernommen und eine Minute später geprüft.
    /// </remarks>
    /// <exception cref="TwitchKonfigurationsFehler">Wenn ein Zugang gespeichert ist, aber keine Client-ID eingestellt ist.</exception>
    public Task<bool> WiederherstellenAsync(CancellationToken ct) => GesperrtAsync(async () =>
    {
        var gespeichert = await _speicher.LadenAsync(ct).ConfigureAwait(false);
        if (gespeichert is null)
        {
            Setzen(null, AnmeldeZustand.Abgemeldet);
            return false;
        }

        var clientId = ClientId();
        var (art, pruefung) = await PruefenAsync(gespeichert.ZugriffsToken, ct).ConfigureAwait(false);
        switch (art)
        {
            case PruefErgebnis.Gueltig when !PasstZurAnwendung(pruefung!, clientId):
                _logger.LogWarning(
                    "Der gespeicherte Twitch-Zugang gehört zu einer anderen Client-ID oder hat nicht alle Berechtigungen; neue Anmeldung nötig.");
                await AblaufenGesperrtAsync().ConfigureAwait(false);
                return false;

            case PruefErgebnis.Gueltig:
                Setzen(await UebernehmenAsync(gespeichert, pruefung!, clientId, ct).ConfigureAwait(false), AnmeldeZustand.Angemeldet);
                PruefungStarten(Pruefintervall);
                return true;

            case PruefErgebnis.Ungueltig:
                try
                {
                    await ErneuernGesperrtAsync(gespeichert, nachAbgleich: false).ConfigureAwait(false);
                }
                catch (TwitchAnmeldeFehler)
                {
                    return false;
                }
                catch (TwitchFehler ex)
                {
                    // Twitch gerade nicht erreichbar: Das Aktualisierungstoken ist noch unverbraucht, später erneut versuchen.
                    _logger.LogWarning(ex, "Der Twitch-Zugang konnte beim Start nicht erneuert werden; neuer Versuch in einer Minute.");
                    Setzen(gespeichert, AnmeldeZustand.Angemeldet);
                    PruefungStarten(PruefintervallNachFehler);
                    return true;
                }

                PruefungStarten(Pruefintervall);
                return true;

            default:
                _logger.LogWarning("Twitch ist nicht erreichbar; der gespeicherte Zugang wird ungeprüft übernommen.");
                Setzen(gespeichert, AnmeldeZustand.Angemeldet);
                PruefungStarten(PruefintervallNachFehler);
                return true;
        }
    }, ct);

    public async Task<GeraeteAnmeldung> AnmeldungBeginnenAsync(CancellationToken ct)
    {
        var clientId = ClientId();
        var felder = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["scopes"] = string.Join(' ', TwitchBerechtigungen.Alle),
        };

        using var http = await PostenAsync("device", felder, ct).ConfigureAwait(false);
        if (!http.IsSuccessStatusCode)
        {
            var meldung = TwitchHttp.Meldung(await TwitchHttp.FehlerLesenAsync(http, ct).ConfigureAwait(false));
            throw http.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound
                ? new TwitchKonfigurationsFehler($"Twitch lehnt die Anmeldung mit der eingestellten Client-ID ab ({meldung}). Bitte die Client-ID prüfen.")
                : new TwitchFehler($"Twitch konnte die Anmeldung gerade nicht beginnen (HTTP {(int)http.StatusCode}). Bitte später erneut versuchen.");
        }

        var antwort = await TwitchHttp.LesenAsync(http, TwitchJson.Default.OAuthGeraeteAntwort, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(antwort.GeraeteCode)
            || string.IsNullOrEmpty(antwort.NutzerCode)
            || !Uri.TryCreate(antwort.PruefAdresse, UriKind.Absolute, out var pruefAdresse))
        {
            throw new TwitchFehler("Twitch hat eine unvollständige Antwort auf die Anmeldung geliefert.");
        }

        var gueltigkeit = antwort.GueltigSekunden > 0 ? TimeSpan.FromSeconds(antwort.GueltigSekunden) : StandardGueltigkeitGeraetecode;
        var intervall = TimeSpan.FromSeconds(Math.Max(antwort.IntervallSekunden, 1));
        return new GeraeteAnmeldung(antwort.GeraeteCode, antwort.NutzerCode, pruefAdresse, _zeit.GetUtcNow() + gueltigkeit, intervall);
    }

    public async Task AnmeldungAbschliessenAsync(GeraeteAnmeldung anmeldung, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(anmeldung);
        var clientId = ClientId();
        var intervall = anmeldung.Abfrageintervall < MindestAbfrageintervall ? MindestAbfrageintervall : anmeldung.Abfrageintervall;

        // Die Restzeit einmal von der Systemuhr nehmen und dann monoton messen, damit ein Sprung der Uhr sie nicht verschiebt.
        var restzeit = anmeldung.GueltigBis - _zeit.GetUtcNow();
        var beginn = _zeit.GetTimestamp();

        OAuthTokenAntwort token;
        while (true)
        {
            await Task.Delay(intervall, _zeit, ct).ConfigureAwait(false);
            if (_zeit.GetElapsedTime(beginn) >= restzeit)
                throw new TwitchAnmeldeFehler("Der Anmeldecode ist abgelaufen. Bitte die Anmeldung neu starten.");

            var (stand, antwort) = await GeraeteTokenAbfragenAsync(clientId, anmeldung.GeraeteCode, ct).ConfigureAwait(false);
            if (stand == GeraeteStand.Erteilt)
            {
                token = antwort!;
                break;
            }

            if (stand == GeraeteStand.Langsamer)
                intervall += Verlangsamung;
        }

        // Ab hier nicht mehr abbrechen: Der Gerätecode ist verbraucht, das Ergebnis muss gespeichert werden.
        var (nutzerId, login, anzeigename) = await ProfilLadenAsync(clientId, token.ZugriffsToken!).ConfigureAwait(false);
        var zugang = new TwitchZugang(
            token.ZugriffsToken!,
            token.AktualisierungsToken,
            _zeit.GetUtcNow().AddSeconds(token.GueltigSekunden),
            token.Berechtigungen ?? TwitchBerechtigungen.Alle,
            nutzerId,
            login,
            anzeigename);

        await GesperrtAsync(async () =>
        {
            await SpeichernAsync(zugang).ConfigureAwait(false);
            Setzen(zugang, AnmeldeZustand.Angemeldet);
            PruefungStarten(Pruefintervall);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
        _logger.LogInformation("Bei Twitch angemeldet als {Login}.", zugang.Login);
    }

    public async Task<string> GueltigesTokenAsync(CancellationToken ct)
    {
        var zugang = Zugang ?? throw NichtAngemeldet();
        if (!LaeuftBaldAb(zugang))
            return zugang.ZugriffsToken;

        return await GesperrtAsync(async () =>
        {
            var aktuell = Zugang ?? throw NichtAngemeldet();
            if (!LaeuftBaldAb(aktuell))
                return aktuell.ZugriffsToken;
            var erneuert = await ErneuernGesperrtAsync(aktuell, nachAbgleich: false).ConfigureAwait(false);
            return erneuert.ZugriffsToken;
        }, ct).ConfigureAwait(false);
    }

    public Task<string> ErneuernNachAblehnungAsync(string abgelehntesToken, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(abgelehntesToken);
        return GesperrtAsync(async () =>
        {
            var aktuell = Zugang ?? throw NichtAngemeldet();
            if (!string.Equals(aktuell.ZugriffsToken, abgelehntesToken, StringComparison.Ordinal))
                return aktuell.ZugriffsToken;

            var erneuert = await ErneuernGesperrtAsync(aktuell, nachAbgleich: false).ConfigureAwait(false);
            return erneuert.ZugriffsToken;
        }, ct);
    }

    public async Task AbmeldenAsync(CancellationToken ct)
    {
        var bisher = await GesperrtAsync(async () =>
        {
            var zugang = Zugang;
            PruefungBeenden();
            Setzen(null, AnmeldeZustand.Abgemeldet);
            await SpeichernAsync(null).ConfigureAwait(false);
            return zugang;
        }, ct).ConfigureAwait(false);

        if (bisher is null)
            return;

        _logger.LogInformation("Von Twitch abgemeldet ({Login}).", bisher.Login);
        await WiderrufenAsync(bisher.ZugriffsToken, ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        Task pruefung;
        lock (_sperre)
        {
            if (_verworfen)
                return;
            _verworfen = true;
            _pruefAbbruch?.Cancel();
            _pruefAbbruch = null;
            pruefung = _pruefung;
        }

        await pruefung.ConfigureAwait(false);
    }

    /// <summary>Führt <paramref name="aktion"/> unter der Erneuerungssperre aus und meldet Änderungen erst danach.</summary>
    private async Task<T> GesperrtAsync<T>(Func<Task<T>> aktion, CancellationToken ct)
    {
        await _erneuerungsSperre.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await aktion().ConfigureAwait(false);
        }
        finally
        {
            _erneuerungsSperre.Release();
            AusstehendesEreignisAusloesen();
        }
    }

    /// <summary>Erneuert per Aktualisierungstoken; nur unter der Erneuerungssperre aufrufen.</summary>
    /// <param name="nachAbgleich">
    /// Ob <paramref name="alt"/> schon aus dem Speicher nachgeladen wurde, weil eine andere App-Instanz erneuert hatte.
    /// Dann wird bei erneuter Ablehnung nicht noch einmal abgeglichen.
    /// </param>
    /// <exception cref="TwitchAnmeldeFehler">Twitch hat die Erneuerung endgültig abgelehnt; der Zustand ist jetzt <see cref="AnmeldeZustand.Abgelaufen"/>.</exception>
    /// <exception cref="TwitchFehler">Twitch war nicht erreichbar; der Zugang bleibt unverändert.</exception>
    private async Task<TwitchZugang> ErneuernGesperrtAsync(TwitchZugang alt, bool nachAbgleich)
    {
        if (string.IsNullOrEmpty(alt.AktualisierungsToken))
        {
            await AblaufenGesperrtAsync().ConfigureAwait(false);
            throw new TwitchAnmeldeFehler(AbgelaufenMeldung);
        }

        var felder = new Dictionary<string, string>
        {
            ["client_id"] = ClientId(),
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = alt.AktualisierungsToken,
        };

        // Ohne Abbruch durch den Aufrufer: Ist die Anfrage unterwegs, kann Twitch das einmalige Aktualisierungstoken
        // schon verbraucht haben; dann muss die Antwort ankommen und gespeichert werden. Begrenzt wird über das Timeout.
        OAuthTokenAntwort? antwort = null;
        string? ablehnung = null;
        using (var http = await PostenAsync("token", felder, CancellationToken.None).ConfigureAwait(false))
        {
            if (http.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
                ablehnung = TwitchHttp.Meldung(await TwitchHttp.FehlerLesenAsync(http, CancellationToken.None).ConfigureAwait(false));
            else if (!http.IsSuccessStatusCode)
                throw new TwitchFehler($"Twitch konnte den Zugang gerade nicht erneuern (HTTP {(int)http.StatusCode}). Bitte später erneut versuchen.");
            else
                antwort = await TwitchHttp.LesenAsync(http, TwitchJson.Default.OAuthTokenAntwort, CancellationToken.None).ConfigureAwait(false);
        }

        if (ablehnung is not null)
        {
            // Läuft die App zweimal, kann die andere Instanz das einmalige Aktualisierungstoken schon eingelöst und das
            // neue gespeichert haben. Dann gilt deren Stand, statt den Zugang zu verwerfen.
            if (!nachAbgleich && await AnderswoErneuertAsync(alt).ConfigureAwait(false) is { } gespeichert)
            {
                _logger.LogInformation("Der Twitch-Zugang wurde inzwischen anderswo erneuert; dessen Aktualisierungstoken wird übernommen.");
                return await ErneuernGesperrtAsync(gespeichert, nachAbgleich: true).ConfigureAwait(false);
            }

            _logger.LogWarning("Twitch hat die Erneuerung des Zugangs abgelehnt ({Meldung}).", ablehnung);
            await AblaufenGesperrtAsync().ConfigureAwait(false);
            throw new TwitchAnmeldeFehler(AbgelaufenMeldung);
        }

        if (string.IsNullOrEmpty(antwort?.ZugriffsToken))
            throw new TwitchFehler("Twitch hat bei der Erneuerung kein Token geliefert.");

        var neu = alt with
        {
            ZugriffsToken = antwort.ZugriffsToken,
            AktualisierungsToken = antwort.AktualisierungsToken ?? alt.AktualisierungsToken,
            LaeuftAb = _zeit.GetUtcNow().AddSeconds(antwort.GueltigSekunden),
            Berechtigungen = antwort.Berechtigungen ?? alt.Berechtigungen,
        };

        // Sofort speichern: Das alte Aktualisierungstoken ist verbraucht.
        await SpeichernAsync(neu).ConfigureAwait(false);
        Setzen(neu, AnmeldeZustand.Angemeldet);
        _logger.LogInformation("Twitch-Zugang für {Login} erneuert.", neu.Login);
        return neu;
    }

    /// <returns>Den gespeicherten Zugang, wenn er zum selben Nutzer gehört, aber ein anderes Aktualisierungstoken trägt.</returns>
    private async Task<TwitchZugang?> AnderswoErneuertAsync(TwitchZugang alt)
    {
        TwitchZugang? gespeichert;
        try
        {
            gespeichert = await _speicher.LadenAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Der gespeicherte Twitch-Zugang konnte zum Abgleich nicht gelesen werden.");
            return null;
        }

        return gespeichert is { AktualisierungsToken.Length: > 0 }
               && string.Equals(gespeichert.NutzerId, alt.NutzerId, StringComparison.Ordinal)
               && !string.Equals(gespeichert.AktualisierungsToken, alt.AktualisierungsToken, StringComparison.Ordinal)
            ? gespeichert
            : null;
    }

    /// <summary>Endgültig gescheitert: Zugang verwerfen, nur unter der Erneuerungssperre aufrufen.</summary>
    private async Task AblaufenGesperrtAsync()
    {
        PruefungBeenden();
        Setzen(null, AnmeldeZustand.Abgelaufen);
        await SpeichernAsync(null).ConfigureAwait(false);
    }

    private async Task<(GeraeteStand Stand, OAuthTokenAntwort? Antwort)> GeraeteTokenAbfragenAsync(
        string clientId, string geraeteCode, CancellationToken ct)
    {
        var felder = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["scopes"] = string.Join(' ', TwitchBerechtigungen.Alle),
            ["device_code"] = geraeteCode,
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
        };

        HttpResponseMessage http;
        try
        {
            http = await PostenAsync("token", felder, ct).ConfigureAwait(false);
        }
        catch (TwitchFehler ex)
        {
            _logger.LogWarning(ex.InnerException, "Abfrage der Geräteanmeldung fehlgeschlagen; nächster Versuch im nächsten Intervall.");
            return (GeraeteStand.Ausstehend, null);
        }

        using (http)
        {
            if (http.IsSuccessStatusCode)
            {
                var token = await TwitchHttp.LesenAsync(http, TwitchJson.Default.OAuthTokenAntwort, ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(token.ZugriffsToken))
                    throw new TwitchAnmeldeFehler("Twitch hat bei der Anmeldung kein Token geliefert.");
                return (GeraeteStand.Erteilt, token);
            }

            var fehler = await TwitchHttp.FehlerLesenAsync(http, ct).ConfigureAwait(false);
            if (Meldet(fehler, "authorization_pending"))
                return (GeraeteStand.Ausstehend, null);
            if (Meldet(fehler, "slow_down"))
                return (GeraeteStand.Langsamer, null);
            if (Meldet(fehler, "access_denied"))
                throw new TwitchAnmeldeFehler("Die Anmeldung wurde auf Twitch abgelehnt.");
            if (Meldet(fehler, "expired_token") || Meldet(fehler, "invalid device code"))
                throw new TwitchAnmeldeFehler("Der Anmeldecode ist abgelaufen oder wurde schon verwendet. Bitte die Anmeldung neu starten.");
            if ((int)http.StatusCode >= 500)
            {
                _logger.LogWarning("Twitch meldet bei der Geräteanmeldung HTTP {Status}; nächster Versuch im nächsten Intervall.", (int)http.StatusCode);
                return (GeraeteStand.Ausstehend, null);
            }

            throw new TwitchAnmeldeFehler($"Twitch hat die Anmeldung abgelehnt ({TwitchHttp.Meldung(fehler)}).");
        }
    }

    private static bool Meldet(TwitchFehlerAntwort? fehler, string code) =>
        string.Equals(fehler?.Meldung, code, StringComparison.OrdinalIgnoreCase)
        || string.Equals(fehler?.Fehler, code, StringComparison.OrdinalIgnoreCase);

    private async Task<(PruefErgebnis Ergebnis, OAuthPruefAntwort? Antwort)> PruefenAsync(string token, CancellationToken ct)
    {
        using var anfrage = new HttpRequestMessage(HttpMethod.Get, new Uri(TwitchEndpunkte.OAuth, "validate"));
        anfrage.Headers.Authorization = new AuthenticationHeaderValue("OAuth", token);
        try
        {
            using var http = await _httpFabrik.CreateClient(TwitchEndpunkte.OAuthClient).SendAsync(anfrage, ct).ConfigureAwait(false);
            if (http.StatusCode == HttpStatusCode.Unauthorized)
                return (PruefErgebnis.Ungueltig, null);
            if (!http.IsSuccessStatusCode)
            {
                _logger.LogWarning("Prüfung des Twitch-Tokens lieferte HTTP {Status}.", (int)http.StatusCode);
                return (PruefErgebnis.NichtErreichbar, null);
            }

            var pruefung = await TwitchHttp.LesenAsync(http, TwitchJson.Default.OAuthPruefAntwort, ct).ConfigureAwait(false);
            return (PruefErgebnis.Gueltig, pruefung);
        }
        catch (Exception ex) when (ex is HttpRequestException or TwitchFehler
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            _logger.LogWarning(ex, "Das Twitch-Token konnte nicht geprüft werden.");
            return (PruefErgebnis.NichtErreichbar, null);
        }
    }

    private static bool PasstZurAnwendung(OAuthPruefAntwort pruefung, string clientId) =>
        string.Equals(pruefung.ClientId, clientId, StringComparison.Ordinal)
        && !string.IsNullOrEmpty(pruefung.NutzerId)
        && TwitchBerechtigungen.Alle.All(b => pruefung.Berechtigungen?.Contains(b, StringComparer.Ordinal) == true);

    /// <summary>Übernimmt Ablauf und Berechtigungen aus der Prüfung; bei geändertem Login auch den Anzeigenamen.</summary>
    private async Task<TwitchZugang> UebernehmenAsync(TwitchZugang gespeichert, OAuthPruefAntwort pruefung, string clientId, CancellationToken ct)
    {
        var zugang = gespeichert with
        {
            LaeuftAb = _zeit.GetUtcNow().AddSeconds(pruefung.GueltigSekunden),
            Berechtigungen = pruefung.Berechtigungen ?? gespeichert.Berechtigungen,
            NutzerId = pruefung.NutzerId!,
        };

        if (string.IsNullOrEmpty(pruefung.Login) || string.Equals(pruefung.Login, gespeichert.Login, StringComparison.Ordinal))
            return zugang;

        try
        {
            var nutzer = await EigenenNutzerLadenAsync(clientId, gespeichert.ZugriffsToken, ct).ConfigureAwait(false);
            zugang = zugang with { Login = nutzer.Login!, Anzeigename = string.IsNullOrEmpty(nutzer.Anzeigename) ? nutzer.Login! : nutzer.Anzeigename };
        }
        catch (TwitchFehler ex)
        {
            _logger.LogWarning(ex, "Der Anzeigename zum geänderten Login konnte nicht geladen werden.");
            zugang = zugang with { Login = pruefung.Login, Anzeigename = pruefung.Login };
        }

        await SpeichernAsync(zugang).ConfigureAwait(false);
        return zugang;
    }

    /// <summary>Id, Login und Anzeigename zum neuen Token, mit wenigen Wiederholungen bei Störungen.</summary>
    /// <exception cref="TwitchAnmeldeFehler">
    /// Wenn das Profil endgültig nicht lädt. Das Token ist dann widerrufen (best effort), damit kein gültiges, aber
    /// nirgends gespeichertes Token zurückbleibt.
    /// </exception>
    private async Task<(string NutzerId, string Login, string Anzeigename)> ProfilLadenAsync(string clientId, string token)
    {
        for (var versuch = 1; ; versuch++)
        {
            try
            {
                return await ProfilEinmalLadenAsync(clientId, token).ConfigureAwait(false);
            }
            catch (TwitchFehler ex) when (versuch < ProfilVersuche)
            {
                _logger.LogWarning(ex, "Das Twitch-Profil konnte nicht geladen werden (Versuch {Versuch} von {Versuche}).", versuch, ProfilVersuche);
                await Task.Delay(ProfilWiederholungsabstand * versuch, _zeit, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TwitchFehler ex)
            {
                _logger.LogWarning(ex, "Das Twitch-Profil ließ sich nicht laden; das neue Token wird widerrufen.");
                await WiderrufenAsync(token, CancellationToken.None).ConfigureAwait(false);
                throw new TwitchAnmeldeFehler(
                    "Die Anmeldung bei Twitch hat geklappt, aber das Twitch-Profil ließ sich nicht laden. Bitte die Anmeldung erneut starten.", ex);
            }
        }
    }

    /// <summary>Profil über Helix <c>users</c>; scheitert Helix, reicht vorerst <c>/oauth2/validate</c> (Login als Anzeigename).</summary>
    private async Task<(string NutzerId, string Login, string Anzeigename)> ProfilEinmalLadenAsync(string clientId, string token)
    {
        try
        {
            var nutzer = await EigenenNutzerLadenAsync(clientId, token, CancellationToken.None).ConfigureAwait(false);
            return (nutzer.Id!, nutzer.Login!, string.IsNullOrEmpty(nutzer.Anzeigename) ? nutzer.Login! : nutzer.Anzeigename);
        }
        catch (TwitchFehler ex)
        {
            var (ergebnis, pruefung) = await PruefenAsync(token, CancellationToken.None).ConfigureAwait(false);
            if (ergebnis != PruefErgebnis.Gueltig || string.IsNullOrEmpty(pruefung?.NutzerId) || string.IsNullOrEmpty(pruefung.Login))
                throw;

            _logger.LogWarning(ex, "Der Anzeigename konnte nicht geladen werden; vorerst gilt der Login.");
            return (pruefung.NutzerId, pruefung.Login, pruefung.Login);
        }
    }

    /// <summary>Holt Id, Login und Anzeigenamen des Token-Inhabers über Helix <c>users</c>.</summary>
    private async Task<HelixNutzerDaten> EigenenNutzerLadenAsync(string clientId, string token, CancellationToken ct)
    {
        using var anfrage = new HttpRequestMessage(HttpMethod.Get, new Uri(TwitchEndpunkte.Helix, "users"));
        anfrage.Headers.Add("Client-Id", clientId);
        anfrage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage http;
        try
        {
            http = await _httpFabrik.CreateClient(TwitchEndpunkte.HelixClient).SendAsync(anfrage, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw Unerreichbar(ex);
        }

        using (http)
        {
            if (!http.IsSuccessStatusCode)
                throw new TwitchAnmeldeFehler($"Das eigene Twitch-Profil konnte nicht geladen werden (HTTP {(int)http.StatusCode}).");

            var seite = await TwitchHttp.LesenAsync(http, TwitchJson.Default.HelixSeiteHelixNutzerDaten, ct).ConfigureAwait(false);
            var nutzer = seite.Daten is { Count: > 0 } daten ? daten[0] : null;
            if (string.IsNullOrEmpty(nutzer?.Id) || string.IsNullOrEmpty(nutzer.Login))
                throw new TwitchAnmeldeFehler("Twitch hat zum Token kein Profil geliefert.");
            return nutzer;
        }
    }

    private async Task WiderrufenAsync(string token, CancellationToken ct)
    {
        var clientId = _einstellungen.Aktuell.TwitchClientId;
        if (string.IsNullOrWhiteSpace(clientId))
            return;

        try
        {
            var felder = new Dictionary<string, string> { ["client_id"] = clientId.Trim(), ["token"] = token };
            using var http = await PostenAsync("revoke", felder, ct).ConfigureAwait(false);
            if (!http.IsSuccessStatusCode)
                _logger.LogWarning("Twitch hat den Widerruf des Tokens mit HTTP {Status} beantwortet.", (int)http.StatusCode);
        }
        catch (TwitchFehler ex)
        {
            _logger.LogWarning(ex, "Das Token konnte bei Twitch nicht widerrufen werden.");
        }
    }

    private async Task<HttpResponseMessage> PostenAsync(string pfad, Dictionary<string, string> felder, CancellationToken ct)
    {
        using var inhalt = new FormUrlEncodedContent(felder);
        try
        {
            var client = _httpFabrik.CreateClient(TwitchEndpunkte.OAuthClient);
            return await client.PostAsync(new Uri(TwitchEndpunkte.OAuth, pfad), inhalt, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw Unerreichbar(ex);
        }
    }

    private static TwitchFehler Unerreichbar(Exception ex) =>
        new("Twitch ist gerade nicht erreichbar. Bitte die Internetverbindung prüfen.", ex);

    /// <summary>Speichert und protokolliert Fehler, statt sie weiterzugeben: Der Zugang im Speicher bleibt gültig.</summary>
    private async Task SpeichernAsync(TwitchZugang? zugang)
    {
        try
        {
            await _speicher.SpeichernAsync(zugang, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Der Twitch-Zugang konnte nicht gespeichert werden.");
        }
    }

    private void PruefungStarten(TimeSpan ersteWartezeit)
    {
        lock (_sperre)
        {
            if (_verworfen)
                return;
            _pruefAbbruch?.Cancel();
            var abbruch = new CancellationTokenSource();
            _pruefAbbruch = abbruch;
            _pruefung = Task.Run(() => PruefSchleifeAsync(ersteWartezeit, abbruch), CancellationToken.None);
        }
    }

    private void PruefungBeenden()
    {
        lock (_sperre)
        {
            _pruefAbbruch?.Cancel();
            _pruefAbbruch = null;
        }
    }

    private async Task PruefSchleifeAsync(TimeSpan wartezeit, CancellationTokenSource abbruch)
    {
        var ct = abbruch.Token;
        try
        {
            while (true)
            {
                await Task.Delay(wartezeit, _zeit, ct).ConfigureAwait(false);
                wartezeit = await RegelmaessigPruefenAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Abgemeldet, abgelaufen oder neu gestartet.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Die regelmäßige Prüfung des Twitch-Zugangs ist ausgefallen.");
        }
        finally
        {
            // Erst austragen, dann verwerfen: PruefungBeenden bricht nur unter der Sperre ab, nie ein verworfenes Objekt.
            lock (_sperre)
            {
                if (_pruefAbbruch == abbruch)
                    _pruefAbbruch = null;
            }

            abbruch.Dispose();
        }
    }

    /// <returns>Abstand bis zur nächsten Prüfung.</returns>
    private async Task<TimeSpan> RegelmaessigPruefenAsync(CancellationToken ct)
    {
        var zugang = Zugang;
        if (zugang is null)
            return Pruefintervall;

        var (ergebnis, pruefung) = await PruefenAsync(zugang.ZugriffsToken, ct).ConfigureAwait(false);
        switch (ergebnis)
        {
            case PruefErgebnis.Gueltig:
                lock (_sperre)
                {
                    if (ReferenceEquals(_zugang, zugang))
                        _zugang = zugang with { LaeuftAb = _zeit.GetUtcNow().AddSeconds(pruefung!.GueltigSekunden) };
                }

                return Pruefintervall;

            case PruefErgebnis.Ungueltig:
                _logger.LogInformation("Twitch meldet das Zugriffstoken als ungültig; es wird erneuert.");
                try
                {
                    await ErneuernNachAblehnungAsync(zugang.ZugriffsToken, ct).ConfigureAwait(false);
                    return Pruefintervall;
                }
                catch (TwitchAnmeldeFehler)
                {
                    // Endgültig abgelaufen; die Schleife ist damit schon abgebrochen.
                    return Pruefintervall;
                }
                catch (TwitchFehler ex)
                {
                    _logger.LogWarning(ex, "Erneuerung nach gescheiterter Prüfung fehlgeschlagen; neuer Versuch in einer Minute.");
                    return PruefintervallNachFehler;
                }

            default:
                return PruefintervallNachFehler;
        }
    }

    private bool LaeuftBaldAb(TwitchZugang zugang) => zugang.LaeuftAb - _zeit.GetUtcNow() <= Vorlauf;

    private string ClientId()
    {
        var clientId = _einstellungen.Aktuell.TwitchClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new TwitchKonfigurationsFehler(
                "Keine Twitch-Client-ID eingestellt. Bitte in den Einstellungen die Client-ID der eigenen Twitch-Anwendung eintragen.");
        }

        return clientId.Trim();
    }

    private TwitchAnmeldeFehler NichtAngemeldet() =>
        new(Zustand == AnmeldeZustand.Abgelaufen ? AbgelaufenMeldung : NichtAngemeldetMeldung);

    private void Setzen(TwitchZugang? zugang, AnmeldeZustand zustand)
    {
        lock (_sperre)
        {
            if (ReferenceEquals(_zugang, zugang) && _zustand == zustand)
                return;
            _zugang = zugang;
            _zustand = zustand;
            _ereignisAusstehend = true;
        }
    }

    private void AusstehendesEreignisAusloesen()
    {
        bool ausloesen;
        lock (_sperre)
        {
            ausloesen = _ereignisAusstehend;
            _ereignisAusstehend = false;
        }

        if (ausloesen)
            Ereignisse.Ausloesen(ZugangGeaendert, this, _logger);
    }

    private enum PruefErgebnis
    {
        Gueltig,
        Ungueltig,
        NichtErreichbar,
    }

    private enum GeraeteStand
    {
        Ausstehend,
        Langsamer,
        Erteilt,
    }
}
