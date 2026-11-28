using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Cavea.Core.Ablage;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Einstellungen;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Updates;

/// <summary>Wo der Updater seine Dateien hat und welche Version läuft.</summary>
/// <param name="Aktuell">Die laufende Version (SemVer).</param>
/// <param name="ZustandsDatei">Was der Updater zwischen zwei Starts behält (<c>update.json</c>).</param>
/// <param name="DownloadOrdner">Wohin Installer und Protokoll geladen werden.</param>
public sealed record UpdateUmgebung(string Aktuell, string ZustandsDatei, string DownloadOrdner)
{
    /// <summary>Die Standardorte im rechnerlokalen Datenordner (<c>%LOCALAPPDATA%\Cavea</c>).</summary>
    public static UpdateUmgebung Standard(CaveaPfade pfade, string aktuell)
    {
        ArgumentNullException.ThrowIfNull(pfade);
        return new(aktuell, pfade.UpdateZustandsDatei, pfade.UpdateOrdner);
    }
}

/// <summary>
/// Die Zustandsmaschine der Updates, nach dem Vorbild von Tesseras Updater; sie läuft auf genau einer Schleife
/// (<see cref="UpdateDienst"/>), die ihre Methoden nacheinander aufruft.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item><b>Prüfen:</b> Release-Liste der GitHub-API mit dem ETag der letzten Antwort (ein „304“ zählt nicht gegen das
/// Limit), mit dem Token aus der Anmeldeinformationsverwaltung, falls vorhanden (bei jeder Prüfung neu gelesen).
/// <see cref="ReleaseAuswahl.Waehlen"/> wählt das neueste passende Release. Fehler werden nur protokolliert und mit
/// wachsender Wartezeit wiederholt (<see cref="Pruefplan"/>).</item>
/// <item><b>Hinweis:</b> einmal je Version (<see cref="UpdateHinweis.Ankuendigen"/>); was gefunden wurde, steht in
/// <c>update.json</c>, damit der Eintrag nach einem Neustart sofort wieder da ist. Ein daraus gelesenes Release wird nur
/// verwendet, wenn <see cref="UpdateRelease.IstEcht"/> gilt; vor einer Installation wird das erneut geprüft.</item>
/// <item><b>Bestätigen:</b> nichts wird ohne Bestätigung geladen oder installiert.</item>
/// <item><b>Laden und prüfen:</b> Prüfsummendatei und Installer als Assets dieses Releases; Größe gegen die Angabe im
/// Release, SHA-256 gegen die Zeile der Prüfsummendatei.</item>
/// <item><b>Installieren:</b> <see cref="IUpdateSystem.InstallierenAsync"/>; Exit-Code 0 und 3010 gelten als Erfolg,
/// 1602 als Abbruch (das Update bleibt angeboten). Eine Kopie, die nicht per Installer installiert ist, wird nie
/// ersetzt: Sie bekommt die Release-Seite.</item>
/// </list>
/// </remarks>
public sealed class Updater
{
    /// <summary>Längste Dauer des Ladens von Prüfsummen und Installer.</summary>
    public static readonly TimeSpan Ladefrist = TimeSpan.FromMinutes(15);

    /// <summary>Exit-Code von msiexec, wenn der Nutzer abgebrochen hat (auch an der Abfrage der Administratorrechte).</summary>
    public const int MsiAbgebrochen = 1602;

    /// <summary>Exit-Code von msiexec, wenn Windows zum Abschluss neu starten muss.</summary>
    public const int MsiNeustartNoetig = 3010;

    /// <summary>Format von <c>update.json</c>.</summary>
    internal const int ZustandVersion = 1;

    /// <summary>Fortschritt wird höchstens in diesen Schritten gemeldet.</summary>
    private const long FortschrittSchritt = 1024 * 1024;

    private readonly IUpdateHttp _http;
    private readonly TimeProvider _zeit;
    private readonly IUpdateSystem _system;
    private readonly IAnmeldedaten _anmeldedaten;
    private readonly UpdateUmgebung _umgebung;
    private readonly ILogger _logger;
    private readonly Action<UpdateHinweis> _melden;
    private readonly Action<UpdateStatus> _veroeffentlichen;
    private readonly AtomareJsonDatei<UpdateZustandDatei> _datei;
    private readonly SemVer _aktuell;
    private readonly Lock _sperre = new();
    private UpdateKonfiguration _konfiguration;
    private UpdateZustandDatei _gespeichert = new();
    private int _fehlschlaege;
    private DateTimeOffset? _letzterFehlschlag;
    private DateTimeOffset _nichtVor;
    private UpdateStatus _status;
    private UpdateStatus _geteilt;

    private Updater(
        IUpdateHttp http,
        TimeProvider zeit,
        IUpdateSystem system,
        IAnmeldedaten anmeldedaten,
        UpdateUmgebung umgebung,
        UpdateKonfiguration konfiguration,
        ILogger logger,
        Action<UpdateHinweis> melden,
        Action<UpdateStatus> veroeffentlichen)
    {
        _http = http;
        _zeit = zeit;
        _system = system;
        _anmeldedaten = anmeldedaten;
        _umgebung = umgebung;
        _konfiguration = konfiguration;
        _logger = logger;
        _melden = melden;
        _veroeffentlichen = veroeffentlichen;
        _aktuell = SemVer.Lesen(umgebung.Aktuell) ?? SemVer.Null;
        _datei = new AtomareJsonDatei<UpdateZustandDatei>(umgebung.ZustandsDatei, UpdateJson.Default.UpdateZustandDatei, logger, zeit);
        _status = new UpdateStatus { Aktuell = umgebung.Aktuell, Installierbar = system.Installierbar };
        _geteilt = _status;
    }

    /// <summary>Der zuletzt veröffentlichte Zustand.</summary>
    public UpdateStatus Status
    {
        get
        {
            lock (_sperre)
                return _geteilt;
        }
    }

    /// <summary>
    /// Erzeugt den Updater und liest, was er sich gemerkt hat. Ein gemerktes Release meldet er sofort, ohne es
    /// anzukündigen.
    /// </summary>
    public static async Task<Updater> ErzeugenAsync(
        IUpdateHttp http,
        TimeProvider zeit,
        IUpdateSystem system,
        IAnmeldedaten anmeldedaten,
        UpdateUmgebung umgebung,
        UpdateKonfiguration konfiguration,
        ILogger logger,
        Action<UpdateHinweis> melden,
        Action<UpdateStatus> veroeffentlichen,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(zeit);
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(anmeldedaten);
        ArgumentNullException.ThrowIfNull(umgebung);
        ArgumentNullException.ThrowIfNull(konfiguration);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(melden);
        ArgumentNullException.ThrowIfNull(veroeffentlichen);

        var updater = new Updater(http, zeit, system, anmeldedaten, umgebung, konfiguration, logger, melden, veroeffentlichen);
        await updater.LadenAsync(ct).ConfigureAwait(false);
        return updater;
    }

    /// <summary>Wann die nächste automatische Prüfung fällig ist (null, solange sie aus sind).</summary>
    public DateTimeOffset? NaechsteFaelligkeit(DateTimeOffset jetzt) => _konfiguration.Aktiv ? Plan().Naechste(jetzt) : null;

    /// <summary>Übernimmt geänderte Einstellungen.</summary>
    public async Task KonfigurierenAsync(UpdateKonfiguration konfiguration, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(konfiguration);
        if (konfiguration.Kanal != _konfiguration.Kanal)
        {
            // Die Liste wird sofort (nach der Startverzögerung) für den neuen Kanal ausgewertet.
            _gespeichert.LetztePruefung = null;
            _gespeichert.ETag = null;
            ReleaseSetzen(_gespeichert.Release is { } r && Angeboten(r, _aktuell, konfiguration.Kanal) ? r : null);
            _fehlschlaege = 0;
            _letzterFehlschlag = null;
        }

        _konfiguration = konfiguration;
        await SpeichernAsync(ct).ConfigureAwait(false);
        Veroeffentlichen();
    }

    /// <summary>Fragt GitHub nach den Releases (automatisch oder auf Wunsch).</summary>
    public async Task PruefenAsync(CancellationToken ct)
    {
        TaetigkeitSetzen(UpdateTaetigkeit.Prueft);
        var jetzt = _zeit.GetUtcNow();
        try
        {
            try
            {
                var release = await AbrufenAsync(ct).ConfigureAwait(false);
                _gespeichert.LetztePruefung = jetzt;
                _fehlschlaege = 0;
                _letzterFehlschlag = null;
                _status = _status with { LetzterFehler = null };
                ReleaseSetzen(release);
                _logger.LogDebug("Update-Prüfung fertig; verfügbar: {Version}.", _gespeichert.Release?.Version ?? "nichts");
            }
            catch (UpdateFehler ex)
            {
                Fehlschlag(jetzt, ex.Message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // Auch ein unerwarteter Fehler zählt als Fehlschlag: Die nächste Prüfung wartet länger.
                _logger.LogError(ex, "Die Suche nach einer neuen Cavea-Version scheiterte unerwartet.");
                Fehlschlag(jetzt, UnerwarteterFehler(ex));
            }

            _status = _status with { Pruefungen = _status.Pruefungen + 1 };
            await SpeichernAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            TaetigkeitSetzen(UpdateTaetigkeit.Ruht);
        }
    }

    private void Fehlschlag(DateTimeOffset jetzt, string meldung)
    {
        _fehlschlaege++;
        _letzterFehlschlag = jetzt;
        _logger.LogInformation("Die Suche nach einer neuen Cavea-Version ist gescheitert ({Fehlschlaege}. Mal in Folge): {Fehler}", _fehlschlaege, meldung);
        _status = _status with { LetzterFehler = meldung };
    }

    private static string UnerwarteterFehler(Exception ex) => $"Unerwarteter Fehler ({ex.GetType().Name}); Einzelheiten im Protokoll.";

    /// <summary>
    /// Installiert das angebotene Release: nach Rückfrage (<paramref name="bestaetigt"/> ist null) oder weil der Nutzer
    /// die Version <paramref name="bestaetigt"/> schon anderswo bestätigt hat.
    /// </summary>
    public async Task InstallierenAsync(string? bestaetigt, CancellationToken ct)
    {
        try
        {
            await VersuchenAsync(bestaetigt, ct).ConfigureAwait(false);
        }
        catch (UpdateFehler ex)
        {
            _logger.LogWarning("Das Update wurde nicht installiert: {Fehler}", ex.Message);
            _status = _status with { InstallFehler = ex.Message };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Etwa ein Fehler im Bestätigungsdialog oder beim Öffnen des Installers.
            _logger.LogError(ex, "Das Update scheiterte unerwartet.");
            _status = _status with { InstallFehler = UnerwarteterFehler(ex) };
        }
        finally
        {
            _status = _status with { Installationen = _status.Installationen + 1 };
            TaetigkeitSetzen(UpdateTaetigkeit.Ruht);
        }
    }

    private static bool Angeboten(UpdateRelease release, SemVer aktuell, UpdateKanal kanal) =>
        SemVer.Lesen(release.Version) is { } v && v > aktuell && (kanal == UpdateKanal.Vorabversionen || !release.Vorabversion);

    private static string StatusText(int status, bool mitToken) => status switch
    {
        401 => "Token ungültig oder abgelaufen (Status 401); bitte den Eintrag „" + UpdateQuelle.TokenZiel + "“ in der Anmeldeinformationsverwaltung erneuern.",
        403 or 429 => $"GitHub hat die Anfrage abgelehnt (Status {status}); vermutlich ist das Limit der Anfragen je Stunde erreicht.",
        404 when mitToken => $"Token hat keinen Zugriff auf {UpdateQuelle.Repository} (Status 404).",
        404 => "Das Repository ist privat: Token in der Anmeldeinformationsverwaltung unter „" + UpdateQuelle.TokenZiel + "“ hinterlegen (Status 404).",
        _ => $"GitHub antwortete mit Status {status}.",
    };

    private async Task LadenAsync(CancellationToken ct)
    {
        UpdateZustandDatei? gelesen = null;
        try
        {
            gelesen = await _datei.LesenAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Der Update-Zustand ließ sich nicht lesen.");
        }

        _gespeichert = gelesen is { Version: ZustandVersion } ? gelesen : new UpdateZustandDatei();

        // Nach einem Update (oder einem anderen Kanal) ist das gefundene Release womöglich nicht mehr neuer. Ein
        // Release, das andere Dateien nennt als die seines Tags, hat nicht Cavea geschrieben.
        if (_gespeichert.Release is { } r)
        {
            r = r with { Name = r.Name ?? string.Empty, Notizen = r.Notizen ?? string.Empty };
            var echt = r.IstEcht();
            if (!echt)
                _logger.LogWarning("Das Release in {Datei} wird nicht verwendet.", _umgebung.ZustandsDatei);
            _gespeichert.Release = echt && Angeboten(r, _aktuell, _konfiguration.Kanal) ? r : null;
        }

        _nichtVor = _zeit.GetUtcNow() + Pruefplan.Startverzoegerung;
        if (_gespeichert.Release is { } angeboten)
            _melden(new UpdateHinweis(angeboten.Version, false));
        Veroeffentlichen();
    }

    private Pruefplan Plan() =>
        new(_konfiguration.Intervall, _gespeichert.LetztePruefung, _fehlschlaege, _letzterFehlschlag, _nichtVor);

    /// <summary>Gibt den Zustand an die Oberfläche weiter.</summary>
    private void Veroeffentlichen()
    {
        var jetzt = _zeit.GetUtcNow();
        _status = _status with
        {
            Aktiv = _konfiguration.Aktiv,
            Kanal = _konfiguration.Kanal,
            IntervallStunden = _konfiguration.IntervallStunden,
            Verfuegbar = _gespeichert.Release,
            LetztePruefung = _gespeichert.LetztePruefung,
            NaechstePruefung = NaechsteFaelligkeit(jetzt),
        };
        lock (_sperre)
            _geteilt = _status;
        _veroeffentlichen(_status);
    }

    private void TaetigkeitSetzen(UpdateTaetigkeit taetigkeit)
    {
        _status = _status with { Taetigkeit = taetigkeit };
        Veroeffentlichen();
    }

    private async Task SpeichernAsync(CancellationToken ct)
    {
        _gespeichert.Version = ZustandVersion;
        try
        {
            await _datei.SchreibenAsync(_gespeichert, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Der Update-Zustand ließ sich nicht speichern.");
        }
    }

    /// <summary>Setzt das angebotene Release und meldet es, wenn es sich geändert hat.</summary>
    private void ReleaseSetzen(UpdateRelease? release)
    {
        var vorher = _gespeichert.Release?.Version;
        var nachher = release?.Version;
        _gespeichert.Release = release;
        if (vorher == nachher)
            return;

        var ankuendigen = nachher is not null && _gespeichert.Angekuendigt != nachher;
        if (ankuendigen)
            _gespeichert.Angekuendigt = nachher;
        if (nachher is not null)
            _logger.LogInformation("Cavea {Version} ist verfügbar (installiert: {Aktuell}).", nachher, _status.Aktuell);
        _melden(new UpdateHinweis(nachher, ankuendigen));
    }

    private async Task<UpdateRelease?> AbrufenAsync(CancellationToken ct)
    {
        var kanal = _konfiguration.Kanal;
        var etag = _gespeichert.ETagKanal == kanal ? _gespeichert.ETag : null;
        var token = _anmeldedaten.Lesen(UpdateQuelle.TokenZiel);
        _status = _status with { TokenGenutzt = token is not null };
        var antwort = await _http.AbrufenAsync(new UpdateAnfrage(UpdateQuelle.ReleasesApi, UpdateQuelle.MaxApiGroesse, token, etag), ct).ConfigureAwait(false);
        switch (antwort.Status)
        {
            case 200:
                var release = ReleaseAuswahl.Waehlen(antwort.Inhalt, kanal, _aktuell);
                _gespeichert.ETag = antwort.ETag;
                _gespeichert.ETagKanal = kanal;
                return release;
            case 304:
                return _gespeichert.Release is { } r && Angeboten(r, _aktuell, kanal) ? r : null;
            default:
                throw new UpdateFehler(StatusText(antwort.Status, token is not null));
        }
    }

    private async Task VersuchenAsync(string? bestaetigt, CancellationToken ct)
    {
        if (_gespeichert.Release is not { } release || !release.IstEcht())
        {
            _status = _status with { InstallFehler = "Kein Update verfügbar." };
            Veroeffentlichen();
            return;
        }

        if (bestaetigt is not null && bestaetigt != release.Version)
        {
            _status = _status with { InstallFehler = $"Version {bestaetigt} wird nicht angeboten (verfügbar: {release.Version})." };
            Veroeffentlichen();
            return;
        }

        var installierbar = _status.Installierbar;
        if (bestaetigt is not null)
        {
            // Anderswo bestätigt: Der Fehler eines früheren Versuchs gilt nicht für diesen.
            _status = _status with { InstallFehler = null };
        }
        else
        {
            TaetigkeitSetzen(UpdateTaetigkeit.Fragt);
            UpdateWahl wahl;
            try
            {
                wahl = await _system.BestaetigenAsync(release, _status.Aktuell, installierbar, ct).ConfigureAwait(false);
            }
            finally
            {
                TaetigkeitSetzen(UpdateTaetigkeit.Ruht);
            }

            // Eine neue Antwort im Dialog: Der Fehler eines früheren Versuchs gilt nicht mehr.
            _status = _status with { InstallFehler = null };
            switch (wahl)
            {
                case UpdateWahl.Spaeter:
                    return;
                case UpdateWahl.SeiteOeffnen:
                    _system.SeiteOeffnen(release.Seite);
                    return;
            }
        }

        if (!installierbar)
        {
            _status = _status with
            {
                InstallFehler = $"Diese Kopie von Cavea ist nicht per Installer installiert; Version {release.Version} gibt es unter {release.Seite}.",
            };
            Veroeffentlichen();
            return;
        }

        _status = _status with { InstallFehler = null };
        try
        {
            await LadenUndInstallierenAsync(release, ct).ConfigureAwait(false);
            _status = _status with { InstallFehler = null };
        }
        catch (UpdateFehler ex)
        {
            _logger.LogWarning("Das Update auf {Version} wurde nicht installiert: {Fehler}", release.Version, ex.Message);
            _status = _status with { InstallFehler = ex.Message };
        }
    }

    private async Task LadenUndInstallierenAsync(UpdateRelease release, CancellationToken ct)
    {
        _status = _status with { Geladen = 0, Gesamt = release.InstallerGroesse > 0 ? release.InstallerGroesse : null };
        TaetigkeitSetzen(UpdateTaetigkeit.Laedt);

        // Das Token wird für den Download neu gelesen; es geht nur an api.github.com (siehe IUpdateHttp.LadenAsync).
        var token = _anmeldedaten.Lesen(UpdateQuelle.TokenZiel);
        var summen = await _http.LadenAsync(
            new UpdateAnfrage(release.PruefsummenAdresse, UpdateQuelle.MaxPruefsummenGroesse, token), Ladefrist, static (_, _) => { }, ct).ConfigureAwait(false);
        if (summen.Status != 200)
            throw new UpdateFehler($"{UpdateQuelle.Pruefsummendatei} ließ sich nicht laden: {StatusText(summen.Status, token is not null)}");
        var erwartet = ReleaseAuswahl.ErwartetePruefsumme(Encoding.UTF8.GetString(summen.Inhalt), release.Installer)
            ?? throw new UpdateFehler($"{UpdateQuelle.Pruefsummendatei} nennt keine Prüfsumme für {release.Installer}.");

        long gemeldet = 0;
        var msi = await _http.LadenAsync(
            new UpdateAnfrage(release.InstallerAdresse, UpdateQuelle.MaxInstallerGroesse, token),
            Ladefrist,
            (geladen, gesamt) =>
            {
                if (geladen - gemeldet < FortschrittSchritt && geladen != gesamt)
                    return;
                gemeldet = geladen;
                FortschrittMelden(geladen, gesamt);
            },
            ct).ConfigureAwait(false);
        if (msi.Status != 200)
            throw new UpdateFehler($"Der Installer ließ sich nicht laden: {StatusText(msi.Status, token is not null)}");

        _status = _status with { Geladen = msi.Inhalt.LongLength };
        if (release.InstallerGroesse > 0 && msi.Inhalt.LongLength != release.InstallerGroesse)
            throw new UpdateFehler($"Der Installer hat {msi.Inhalt.LongLength} Bytes statt {release.InstallerGroesse}; er wurde nicht installiert.");

        var tatsaechlich = Convert.ToHexStringLower(SHA256.HashData(msi.Inhalt));
        if (tatsaechlich != erwartet)
        {
            throw new UpdateFehler(
                $"Der Installer passt nicht zu seiner Prüfsumme in {UpdateQuelle.Pruefsummendatei} (erwartet {erwartet}, erhalten {tatsaechlich}); er wurde nicht installiert.");
        }

        var ordner = _system.Ordner(_umgebung.DownloadOrdner);
        var pfad = await InstallerSchreibenAsync(ordner, release.Installer, msi.Inhalt, ct).ConfigureAwait(false);
        var protokoll = Path.Combine(ordner, $"install-{release.Version}.log");
        TaetigkeitSetzen(UpdateTaetigkeit.Installiert);
        _logger.LogInformation("Installiere das Update {Version} ({Installer}).", release.Version, pfad);
        var code = await _system.InstallierenAsync(pfad, protokoll, erwartet, ct).ConfigureAwait(false);
        switch (code)
        {
            case 0:
                _logger.LogInformation("Das Update {Version} ist installiert.", release.Version);
                break;
            case MsiNeustartNoetig:
                _logger.LogInformation("Das Update {Version} ist installiert; Windows muss neu starten.", release.Version);
                break;
            case MsiAbgebrochen:
                throw new UpdateFehler("Die Installation wurde abgebrochen.");
            default:
                throw new UpdateFehler(string.Create(CultureInfo.InvariantCulture, $"Der Installer ist mit Code {code} gescheitert; siehe {protokoll}."));
        }
    }

    private void FortschrittMelden(long geladen, long? gesamt)
    {
        UpdateStatus status;
        lock (_sperre)
        {
            _geteilt = _geteilt with { Geladen = geladen, Gesamt = gesamt ?? _geteilt.Gesamt };
            status = _geteilt;
        }

        _veroeffentlichen(status);
    }

    /// <summary>Schreibt den geprüften Installer nach <paramref name="ordner"/> und entfernt ältere Installer und Protokolle.</summary>
    private async Task<string> InstallerSchreibenAsync(string ordner, string name, byte[] daten, CancellationToken ct)
    {
        if (name.IndexOfAny(['/', '\\', ':']) >= 0 || name.StartsWith('.') || name != Path.GetFileName(name))
            throw new UpdateFehler($"„{name}“ ist kein Dateiname.");
        try
        {
            Directory.CreateDirectory(ordner);
            foreach (var alt in Directory.EnumerateFiles(ordner))
            {
                var datei = Path.GetFileName(alt);
                var veraltet = (datei.StartsWith("Cavea-", StringComparison.Ordinal) && datei.EndsWith(".msi", StringComparison.Ordinal))
                    || (datei.StartsWith("install-", StringComparison.Ordinal) && datei.EndsWith(".log", StringComparison.Ordinal));
                if (!veraltet)
                    continue;
                try
                {
                    File.Delete(alt);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.LogDebug(ex, "{Datei} ließ sich nicht löschen.", alt);
                }
            }

            var pfad = Path.Combine(ordner, name);
            await AtomareDatei.SchreibenAsync(pfad, daten, _logger, ct).ConfigureAwait(false);
            return pfad;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UpdateFehler($"Der Installer ließ sich nicht in {ordner} speichern: {ex.Message}", ex);
        }
    }
}
