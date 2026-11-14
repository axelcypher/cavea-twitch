using Cavea.Core.Kanaele;

namespace Cavea.Core.Yamtrack;

/// <summary>Was ein Player gerade tut, soweit es für die Watchtime zählt.</summary>
public enum Abspielzustand
{
    /// <summary>Kein Bild: wartet, startet, offline, Fehler (auch während eines automatischen Neustarts) oder beendet.</summary>
    Steht,

    /// <summary>mpv puffert; zählt nur kurz nach echter Wiedergabe (siehe <see cref="ZuschauSitzungen.PufferKulanz"/>).</summary>
    Puffert,

    /// <summary>mpv spielt ab; zählt voll, auch stumm oder als Hintergrund-Tab.</summary>
    Spielt,
}

/// <summary>
/// Ein offener Player, also ein Stream-Tab oder eine Kachel im Multiview. Jeder Player sammelt eigene Minuten,
/// unabhängig von Tracking-Plätzen und Schattenplayern.
/// </summary>
/// <param name="StelleId">Stabile Kennung des Players, solange er offen ist (auch beim Umhängen zwischen Tab und Kachel).</param>
/// <param name="Kanal">Kanal des Players.</param>
/// <param name="Zustand">Aktueller Wiedergabezustand.</param>
/// <param name="Live">Letzter bekannter Live-Status des Kanals (Kategorie, Stream-ID), falls bekannt.</param>
public sealed record Abspielstelle(string StelleId, Kanal Kanal, Abspielzustand Zustand, LiveStatus? Live);

/// <summary>
/// Ein Bericht an <c>POST /api/tracker/v1/scrobble</c>: kumulative Minuten einer Sitzung zum Zeitpunkt
/// <see cref="BerichtetAm"/>. Ein späterer Bericht derselben Sitzung ersetzt einen früheren, der Server zählt nur die Differenz.
/// </summary>
/// <param name="SitzungsId">Vom Client erzeugte, eindeutige Sitzungskennung (höchstens 64 Zeichen).</param>
/// <param name="KanalId">Twitch-Nutzer-ID des Kanals (<c>media_id</c>).</param>
/// <param name="Login">Login des Kanals.</param>
/// <param name="Anzeigename">Anzeigename des Kanals.</param>
/// <param name="Profilbild">Adresse des Profilbilds, falls bekannt.</param>
/// <param name="Minuten">Kumulative Minuten dieser Sitzung, mindestens 1.</param>
/// <param name="GestartetAm">Beginn der Sitzung.</param>
/// <param name="BerichtetAm">Stand des Berichts bzw. Ende der Sitzung.</param>
/// <param name="KategorieId">Kategorie, für die das Delta dieses Berichts gilt.</param>
/// <param name="KategorieName">Name der Kategorie.</param>
/// <param name="StreamId">Twitch-ID des Streams.</param>
/// <param name="StreamTitel">Titel des Streams.</param>
public sealed record ScrobbleBericht(
    string SitzungsId,
    string KanalId,
    string Login,
    string Anzeigename,
    string? Profilbild,
    int Minuten,
    DateTimeOffset GestartetAm,
    DateTimeOffset BerichtetAm,
    string? KategorieId,
    string? KategorieName,
    string? StreamId,
    string? StreamTitel);

/// <summary>Antwort von <c>GET /api/tracker/v1/me</c>.</summary>
/// <param name="Nutzername">Yamtrack-Nutzer, dem das Token gehört.</param>
/// <param name="ApiVersion">API-Version des Servers.</param>
/// <param name="ScrobbleTypen">Aktivierte Scrobble-Typen, etwa „game“ oder „twitch“.</param>
public sealed record YamtrackKonto(string Nutzername, int ApiVersion, IReadOnlyList<string> ScrobbleTypen)
{
    /// <summary>Medientyp der Twitch-Watchtime laut API-Vertrag.</summary>
    public const string TwitchTyp = "twitch";

    /// <summary>Ob der Nutzer Twitch in Yamtrack aktiviert hat; sonst sendet Cavea nichts.</summary>
    public bool TwitchAktiv => ScrobbleTypen.Contains(TwitchTyp, StringComparer.Ordinal);
}

/// <summary>Wie ein Fehler von Yamtrack zu behandeln ist.</summary>
public enum YamtrackFehlerArt
{
    /// <summary>Netz, Zeitüberschreitung, 429 oder 5xx: später erneut senden.</summary>
    Voruebergehend,

    /// <summary>401: Token falsch oder widerrufen.</summary>
    TokenUngueltig,

    /// <summary>Twitch ist in Yamtrack deaktiviert (403 <c>media_type_disabled</c> bzw. fehlt in <c>scrobble_types</c>).</summary>
    TwitchDeaktiviert,

    /// <summary>Adresse falsch (404, 405, keine Yamtrack-Antwort) oder Zugriff verweigert.</summary>
    Konfiguration,

    /// <summary>400: Der Server lehnt genau diesen Bericht dauerhaft ab; erneutes Senden hilft nicht.</summary>
    Abgelehnt,
}

/// <summary>Fehler bei der Verbindung zu Yamtrack; die Meldung ist für Nutzer formuliert und enthält nie das Token.</summary>
public sealed class YamtrackFehler : Exception
{
    public YamtrackFehler(YamtrackFehlerArt art, string meldung, int statusCode = 0, string? code = null, Exception? innere = null)
        : base(meldung, innere)
    {
        Art = art;
        StatusCode = statusCode;
        Code = code;
    }

    public YamtrackFehlerArt Art { get; }

    /// <summary>HTTP-Status; 0, wenn Yamtrack nicht erreichbar war.</summary>
    public int StatusCode { get; }

    /// <summary>Fehlercode aus der Antwort, etwa <c>session_conflict</c>.</summary>
    public string? Code { get; }
}

/// <summary>Die Tracker-API von Yamtrack (yamtrack-plus).</summary>
public interface IYamtrackClient
{
    /// <exception cref="YamtrackFehler">Bei jedem Fehler.</exception>
    Task<YamtrackKonto> KontoAbfragenAsync(Uri adresse, string token, CancellationToken ct);

    /// <exception cref="YamtrackFehler">Bei jedem Fehler.</exception>
    Task ScrobbelnAsync(Uri adresse, string token, ScrobbleBericht bericht, CancellationToken ct);
}

/// <summary>Speichert das Yamtrack-Token dauerhaft; die Windows-Implementierung verschlüsselt mit DPAPI.</summary>
public interface IYamtrackTokenSpeicher
{
    Task<string?> LadenAsync(CancellationToken ct);

    /// <param name="token">null löscht das gespeicherte Token.</param>
    /// <param name="ct">Abbruch.</param>
    Task SpeichernAsync(string? token, CancellationToken ct);
}

public enum YamtrackZustand
{
    /// <summary>In den Einstellungen ausgeschaltet.</summary>
    Aus,

    /// <summary>Eingeschaltet, aber Adresse oder Token fehlen.</summary>
    NichtEingerichtet,

    /// <summary>Alles gesendet; die letzte Verbindung war erfolgreich oder es gab noch nichts zu senden.</summary>
    Bereit,

    /// <summary>Berichte warten auf das Senden.</summary>
    Wartet,

    /// <summary>Der letzte Versuch scheiterte; Berichte bleiben gespeichert und gehen später raus.</summary>
    Fehler,
}

/// <summary>Zustand des Scrobblings für die Statusleiste.</summary>
/// <param name="Zustand">Grobzustand.</param>
/// <param name="Text">Kurzer deutscher Anzeigetext.</param>
/// <param name="Ausstehend">Zahl noch nicht gesendeter Berichte.</param>
public sealed record YamtrackStatus(YamtrackZustand Zustand, string Text, int Ausstehend);

/// <summary>Ergebnis von „Verbindung testen“.</summary>
/// <param name="Erfolgreich">Ob Verbindung, Token und die Twitch-Freigabe passen.</param>
/// <param name="Meldung">Deutscher Text für die Einstellungen.</param>
public sealed record YamtrackPruefung(bool Erfolgreich, string Meldung);

/// <summary>
/// Meldet die tatsächlich gesehenen Minuten je Player an Yamtrack: Sitzungen, kumulative Minuten, Berichtstakt,
/// dauerhafte Warteschlange mit Wiederholung. Stört nie die Wiedergabe: Fehler landen im <see cref="Status"/>.
/// </summary>
/// <remarks>Threadsicher; <see cref="StatusGeaendert"/> kommt auf beliebigen Threads.</remarks>
public interface IYamtrackScrobbler : IAsyncDisposable
{
    YamtrackStatus Status { get; }

    /// <summary>Ob ein Token gespeichert ist (das Token selbst verlässt den Dienst nie).</summary>
    bool HatToken { get; }

    event EventHandler? StatusGeaendert;

    /// <summary>Lädt Token und gespeicherte Warteschlange und startet den Takt.</summary>
    Task StartenAsync(CancellationToken ct);

    /// <summary>Übernimmt den aktuellen Zustand aller offenen Player; fehlende Player gelten als geschlossen.</summary>
    void Abgleichen(IReadOnlyList<Abspielstelle> stellen);

    /// <param name="token">Neues Token; null oder leer löscht es.</param>
    /// <param name="ct">Abbruch.</param>
    Task TokenSpeichernAsync(string? token, CancellationToken ct);

    /// <summary>Prüft Adresse und Token mit <c>GET /api/tracker/v1/me</c> und ob Twitch als Scrobble-Typ aktiviert ist.</summary>
    /// <param name="adresse">Eingegebene Adresse.</param>
    /// <param name="token">Eingegebenes Token; null oder leer nimmt das gespeicherte.</param>
    /// <param name="ct">Abbruch.</param>
    Task<YamtrackPruefung> VerbindungTestenAsync(string adresse, string? token, CancellationToken ct);

    /// <summary>
    /// Beim Beenden der App: schließt alle Sitzungen mit einem letzten Bericht, speichert die Warteschlange und sendet,
    /// bis <paramref name="ct"/> abbricht. Was nicht rausging, geht beim nächsten Start raus.
    /// </summary>
    Task BeendenAsync(CancellationToken ct);
}
