using System.Threading.Channels;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Einstellungen;
using Cavea.Core.Gemeinsam;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Updates;

/// <summary>Zugriff der Oberfläche auf die Updates.</summary>
/// <remarks><see cref="StatusGeaendert"/> und <see cref="Hinweis"/> kommen auf einem Hintergrund-Thread.</remarks>
public interface IUpdateDienst
{
    /// <summary>Der aktuelle Zustand.</summary>
    UpdateStatus Status { get; }

    /// <summary>Der Zustand hat sich geändert.</summary>
    event EventHandler? StatusGeaendert;

    /// <summary>Eine neue Version wurde gefunden (oder wird nicht mehr angeboten).</summary>
    event EventHandler<UpdateHinweis>? Hinweis;

    /// <summary>Startet die Schleife; die erste automatische Prüfung folgt nach <see cref="Pruefplan.Startverzoegerung"/>.</summary>
    void Starten();

    /// <summary>Sucht jetzt nach einer neuen Version, auch wenn die automatische Prüfung aus ist.</summary>
    /// <exception cref="UpdateFehler">Wenn gerade installiert wird oder der Dialog offen ist.</exception>
    void Pruefen();

    /// <summary>Fragt im Bestätigungsdialog, ob das angebotene Release installiert werden soll.</summary>
    /// <exception cref="UpdateFehler">Wenn keins angeboten wird oder gerade installiert wird.</exception>
    void Fragen();

    /// <summary>Installiert <paramref name="version"/>, die der Nutzer schon bestätigt hat.</summary>
    /// <returns>Was als Nächstes passiert.</returns>
    /// <exception cref="UpdateFehler">Wenn die Version nicht angeboten wird, diese Kopie nicht installierbar ist oder gerade installiert wird.</exception>
    string Installieren(string version);
}

/// <summary>
/// Die Schleife des Updaters: führt die Befehle der Oberfläche und die fälligen Prüfungen nacheinander auf einem
/// Hintergrund-Task aus und übernimmt geänderte Einstellungen. Wie Tesseras Handle prüft er Anfragen, bevor er sie
/// einreiht: eine Installation zur Zeit, keine Prüfung, solange eine eingereiht ist.
/// </summary>
public sealed class UpdateDienst : IUpdateDienst, IAsyncDisposable
{
    /// <summary>Längster Schlaf am Stück, damit Ruhezustand und umgestellte Uhren die Planung nicht verschieben.</summary>
    internal static readonly TimeSpan LaengsterSchlaf = TimeSpan.FromMinutes(15);

    private readonly IUpdateHttp _http;
    private readonly TimeProvider _zeit;
    private readonly IUpdateSystem _system;
    private readonly IAnmeldedaten _anmeldedaten;
    private readonly IEinstellungen _einstellungen;
    private readonly UpdateUmgebung _umgebung;
    private readonly ILogger<UpdateDienst> _logger;
    private readonly Channel<Befehl> _befehle = Channel.CreateUnbounded<Befehl>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _ende = new();
    private readonly Lock _sperre = new();
    private UpdateStatus _status;
    private UpdateKonfiguration _konfiguration;
    private Task? _lauf;
    private int _installationAusstehend;
    private int _pruefungAusstehend;
    private int _entsorgt;

    public UpdateDienst(
        IUpdateHttp http,
        TimeProvider zeit,
        IUpdateSystem system,
        IAnmeldedaten anmeldedaten,
        IEinstellungen einstellungen,
        UpdateUmgebung umgebung,
        ILogger<UpdateDienst> logger)
    {
        ArgumentNullException.ThrowIfNull(umgebung);
        ArgumentNullException.ThrowIfNull(einstellungen);
        ArgumentNullException.ThrowIfNull(system);
        _http = http;
        _zeit = zeit;
        _system = system;
        _anmeldedaten = anmeldedaten;
        _einstellungen = einstellungen;
        _umgebung = umgebung;
        _logger = logger;
        _konfiguration = UpdateKonfiguration.Aus(einstellungen.Aktuell);
        // Bis der Updater läuft, zeigt der Status schon, was feststeht.
        _status = new UpdateStatus
        {
            Aktuell = umgebung.Aktuell,
            Installierbar = system.Installierbar,
            Aktiv = _konfiguration.Aktiv,
            Kanal = _konfiguration.Kanal,
            IntervallStunden = _konfiguration.IntervallStunden,
        };
    }

    public event EventHandler? StatusGeaendert;

    public event EventHandler<UpdateHinweis>? Hinweis;

    public UpdateStatus Status
    {
        get
        {
            lock (_sperre)
                return _status;
        }
    }

    public void Starten()
    {
        lock (_sperre)
        {
            if (_lauf is not null || Volatile.Read(ref _entsorgt) != 0)
                return;
            _einstellungen.Geaendert += BeiEinstellungenGeaendert;
            // Eine Änderung zwischen Konstruktor und Start kam ohne Abo nicht an.
            _konfiguration = UpdateKonfiguration.Aus(_einstellungen.Aktuell);
            _lauf = Task.Run(() => LaufenAsync(_ende.Token));
        }
    }

    public void Pruefen()
    {
        // Läuft schon eine Prüfung oder ist eine eingereiht, genügt sie.
        if (Bereit().Taetigkeit == UpdateTaetigkeit.Prueft || Interlocked.CompareExchange(ref _pruefungAusstehend, 1, 0) != 0)
            return;
        try
        {
            Senden(new Befehl(BefehlArt.Pruefen, null, null));
        }
        catch
        {
            Volatile.Write(ref _pruefungAusstehend, 0);
            throw;
        }
    }

    public void Fragen()
    {
        if (Bereit().Verfuegbar is null)
            throw new UpdateFehler("Kein Update verfügbar.");
        InstallationSenden(null);
    }

    public string Installieren(string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        var status = Bereit();
        if (status.Verfuegbar is not { } release)
            throw new UpdateFehler("Kein Update verfügbar („Jetzt prüfen“ sucht danach).");
        if (release.Version != version)
            throw new UpdateFehler($"Version {version} wird nicht angeboten (verfügbar: {release.Version}).");
        if (!status.Installierbar)
            throw new UpdateFehler($"Diese Kopie von Cavea ist nicht per Installer installiert; Version {release.Version} gibt es unter {release.Seite}.");
        InstallationSenden(version);
        return $"Cavea {version} wird geladen; der Installer startet, sobald er geprüft ist.";
    }

    /// <summary>Beendet die Schleife beim nächsten Aufwachen; ein laufender Installer läuft weiter.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _entsorgt, 1) != 0)
            return;

        _einstellungen.Geaendert -= BeiEinstellungenGeaendert;
        _befehle.Writer.TryComplete();
        await _ende.CancelAsync().ConfigureAwait(false);
        Task? lauf;
        lock (_sperre)
            lauf = _lauf;
        if (lauf is not null)
        {
            try
            {
                await lauf.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                _logger.LogDebug("Der Updater endete nicht rechtzeitig.");
            }
        }

        _ende.Dispose();
    }

    /// <summary>Ob gerade eine Anfrage angenommen werden kann (Tesseras <c>idle</c>).</summary>
    private UpdateStatus Bereit()
    {
        if (Volatile.Read(ref _installationAusstehend) != 0)
            throw new UpdateFehler("Ein Update wird gerade installiert.");
        var status = Status;
        return status.Taetigkeit switch
        {
            UpdateTaetigkeit.Fragt => throw new UpdateFehler("Der Update-Dialog ist offen."),
            UpdateTaetigkeit.Laedt or UpdateTaetigkeit.Installiert => throw new UpdateFehler("Ein Update wird gerade installiert."),
            _ => status,
        };
    }

    private void InstallationSenden(string? bestaetigt)
    {
        if (Interlocked.CompareExchange(ref _installationAusstehend, 1, 0) != 0)
            throw new UpdateFehler("Ein Update wird gerade installiert.");
        try
        {
            Senden(new Befehl(BefehlArt.Installieren, bestaetigt, null));
        }
        catch
        {
            Volatile.Write(ref _installationAusstehend, 0);
            throw;
        }
    }

    private void Senden(Befehl befehl)
    {
        if (!_befehle.Writer.TryWrite(befehl))
            throw new UpdateFehler("Der Updater läuft nicht.");
    }

    private void BeiEinstellungenGeaendert(object? sender, EventArgs e)
    {
        var neu = UpdateKonfiguration.Aus(_einstellungen.Aktuell);
        lock (_sperre)
        {
            if (neu == _konfiguration)
                return;
            _konfiguration = neu;
        }

        _befehle.Writer.TryWrite(new Befehl(BefehlArt.Konfigurieren, null, neu));
    }

    private void StatusSetzen(UpdateStatus status)
    {
        lock (_sperre)
            _status = status;
        Ereignisse.Ausloesen(StatusGeaendert, this, _logger);
    }

    private void HinweisMelden(UpdateHinweis hinweis) => Ereignisse.Ausloesen(Hinweis, this, hinweis, _logger);

    private async Task LaufenAsync(CancellationToken ct)
    {
        try
        {
            UpdateKonfiguration konfiguration;
            lock (_sperre)
                konfiguration = _konfiguration;
            var updater = await Updater.ErzeugenAsync(
                _http, _zeit, _system, _anmeldedaten, _umgebung, konfiguration, _logger, HinweisMelden, StatusSetzen, ct).ConfigureAwait(false);

            Task<bool>? lesen = null;
            while (!ct.IsCancellationRequested)
            {
                var jetzt = _zeit.GetUtcNow();
                var faellig = updater.NaechsteFaelligkeit(jetzt);
                if (faellig is { } f && f <= jetzt)
                {
                    await updater.PruefenAsync(ct).ConfigureAwait(false);
                    continue;
                }

                var warten = faellig is { } g && g - jetzt < LaengsterSchlaf ? g - jetzt : LaengsterSchlaf;
                lesen ??= _befehle.Reader.WaitToReadAsync(ct).AsTask();
                using (var schlaf = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    var wecker = Task.Delay(warten, _zeit, schlaf.Token);
                    await Task.WhenAny(lesen, wecker).ConfigureAwait(false);
                    await schlaf.CancelAsync().ConfigureAwait(false);
                }

                if (!lesen.IsCompleted)
                    continue;
                if (!await lesen.ConfigureAwait(false))
                    return;
                lesen = null;
                while (_befehle.Reader.TryRead(out var befehl))
                    await BehandelnAsync(updater, befehl, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Der Updater ist nach einem internen Fehler stehen geblieben.");
            StatusSetzen(Status with
            {
                Taetigkeit = UpdateTaetigkeit.Ruht,
                LetzterFehler = "Der Updater ist nach einem internen Fehler stehen geblieben; nach einem Neustart von Cavea sucht er wieder.",
            });
        }
        finally
        {
            // Ohne Schleife nimmt niemand mehr Befehle an: Senden meldet dann „Der Updater läuft nicht.“
            _befehle.Writer.TryComplete();
        }
    }

    private async Task BehandelnAsync(Updater updater, Befehl befehl, CancellationToken ct)
    {
        try
        {
            switch (befehl.Art)
            {
                case BefehlArt.Konfigurieren:
                    await updater.KonfigurierenAsync(befehl.Konfiguration!, ct).ConfigureAwait(false);
                    break;
                case BefehlArt.Pruefen:
                    try
                    {
                        await updater.PruefenAsync(ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        Volatile.Write(ref _pruefungAusstehend, 0);
                    }

                    break;
                case BefehlArt.Installieren:
                    try
                    {
                        await updater.InstallierenAsync(befehl.Version, ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        Volatile.Write(ref _installationAusstehend, 0);
                    }

                    break;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Ein einzelner Befehl darf die Schleife nicht beenden.
            _logger.LogError(ex, "Ein Update-Befehl ({Art}) scheiterte unerwartet.", befehl.Art);
        }
    }

    private enum BefehlArt
    {
        Konfigurieren,
        Pruefen,
        Installieren,
    }

    private sealed record Befehl(BefehlArt Art, string? Version, UpdateKonfiguration? Konfiguration);
}
