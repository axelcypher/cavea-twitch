using System.ComponentModel;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Cavea.Wiedergabe.Streamlink;

/// <summary>
/// Streamlink als lokaler HTTP-Server für einen Twitch-Kanal (<see cref="StreamlinkArgumente.FuerWiedergabe"/>).
/// Bereit ist die Sitzung, sobald Streamlink die Serveradresse ausgibt.
/// </summary>
internal sealed class StreamlinkSitzung : IStreamlinkSitzung
{
    /// <summary>Normal meldet Streamlink sich nach zwei bis drei Sekunden.</summary>
    private static readonly TimeSpan Bereitschaftsfrist = TimeSpan.FromSeconds(30);

    private readonly Lock _sperre = new();
    private readonly StreamlinkProtokoll _protokoll = new();
    private readonly TaskCompletionSource<Uri> _bereit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string _login;
    private readonly ILogger _logger;
    private StreamlinkProzess? _prozess;
    private int _freigegeben;

    private StreamlinkSitzung(string login, ILogger logger)
    {
        _login = login;
        _logger = logger;
    }

    public Uri Adresse { get; private set; } = null!;

    public Task<StreamlinkEnde> Ende { get; private set; } = null!;

    /// <exception cref="StreamlinkFehler">Wenn Streamlink fehlt, der Kanal nicht sendet oder Streamlink aufgibt.</exception>
    public static async Task<StreamlinkSitzung> StartenAsync(StreamlinkAuftrag auftrag, ILogger logger, TimeProvider zeit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(auftrag);
        var programm = StreamlinkSuche.Finden(auftrag.Programm) ?? throw StreamlinkFehler.NichtGefunden(auftrag.Programm);
        var argumente = StreamlinkArgumente.FuerWiedergabe(auftrag.Login, auftrag.Qualitaet, auftrag.NiedrigeLatenz);
        ct.ThrowIfCancellationRequested();

        var sitzung = new StreamlinkSitzung(auftrag.Login, logger);
        try
        {
            sitzung._prozess = StreamlinkProzess.Starten(programm, argumente, sitzung.ZeileVerarbeiten, logger);
        }
        catch (Win32Exception e)
        {
            logger.LogError(e, "{Programm} ließ sich nicht starten.", programm);
            throw StreamlinkFehler.Abgebrochen(e.Message);
        }

        logger.LogInformation(
            "Streamlink (PID {Pid}) startet für {Kanal} in {Qualitaet}, niedrige Latenz: {NiedrigeLatenz}.",
            sitzung._prozess.Kennung, auftrag.Login, auftrag.Qualitaet, auftrag.NiedrigeLatenz);
        sitzung.Ende = sitzung.EndeAbwartenAsync(sitzung._prozess);

        try
        {
            sitzung.Adresse = await sitzung._bereit.Task.WaitAsync(Bereitschaftsfrist, zeit, ct).ConfigureAwait(false);
            return sitzung;
        }
        catch (TimeoutException)
        {
            await sitzung.DisposeAsync().ConfigureAwait(false);
            throw StreamlinkFehler.Zeitueberschreitung();
        }
        catch
        {
            await sitzung.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _freigegeben, 1) != 0)
            return;
        if (_prozess is not null)
            await _prozess.DisposeAsync().ConfigureAwait(false);
    }

    private void ZeileVerarbeiten(string zeile, bool fehlerausgabe)
    {
        StreamlinkZeile eingeordnet;
        Uri? adresse;
        lock (_sperre)
        {
            eingeordnet = _protokoll.Verarbeiten(zeile);
            adresse = _protokoll.Adresse;
        }

        switch (eingeordnet.Art)
        {
            case StreamlinkZeilenArt.Adresse when adresse is not null:
                _logger.LogInformation("Streamlink für {Kanal} bereit unter {Adresse}.", _login, adresse);
                _bereit.TrySetResult(adresse);
                break;
            case StreamlinkZeilenArt.KeineStreams or StreamlinkZeilenArt.Werbung:
                _logger.LogInformation("Streamlink ({Kanal}): {Zeile}", _login, eingeordnet.Text);
                break;
            case StreamlinkZeilenArt.Sonstiges when !fehlerausgabe:
                _logger.LogDebug("Streamlink ({Kanal}): {Zeile}", _login, eingeordnet.Text);
                break;
            default:
                _logger.LogWarning("Streamlink ({Kanal}): {Zeile}", _login, eingeordnet.Text);
                break;
        }
    }

    private async Task<StreamlinkEnde> EndeAbwartenAsync(StreamlinkProzess prozess)
    {
        var code = await prozess.Ende.ConfigureAwait(false);
        StreamlinkFehler? gemeldet;
        StreamlinkFehler fehlerBeimEnde;
        lock (_sperre)
        {
            gemeldet = _protokoll.Fehler;
            fehlerBeimEnde = _protokoll.FehlerBeimEnde(code);
        }

        if (Volatile.Read(ref _freigegeben) != 0)
        {
            _bereit.TrySetCanceled();
            return new StreamlinkEnde(code, null);
        }

        // Endet Streamlink, bevor es bereit war, ist das der Grund für den gescheiterten Start.
        _bereit.TrySetException(fehlerBeimEnde);
        _logger.LogInformation("Streamlink für {Kanal} beendet (Code {Code}).", _login, code);
        return new StreamlinkEnde(code, code == 0 ? gemeldet : fehlerBeimEnde);
    }
}

/// <summary>Startet echte Streamlink-Prozesse.</summary>
internal sealed class StreamlinkStarter(ILoggerFactory loggerFactory, TimeProvider zeit) : IStreamlinkStarter
{
    private static readonly TimeSpan Abfragefrist = TimeSpan.FromSeconds(30);

    private readonly ILogger _logger = loggerFactory.CreateLogger<StreamlinkStarter>();

    public async Task<IStreamlinkSitzung> StartenAsync(StreamlinkAuftrag auftrag, CancellationToken ct) =>
        await StreamlinkSitzung.StartenAsync(auftrag, loggerFactory.CreateLogger<StreamlinkSitzung>(), zeit, ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<string>> QualitaetenAsync(string login, string programm, CancellationToken ct)
    {
        var pfad = StreamlinkSuche.Finden(programm) ?? throw StreamlinkFehler.NichtGefunden(programm);
        var ausgabe = new StringBuilder();
        var sperre = new Lock();
        var prozess = StreamlinkProzess.Starten(
            pfad,
            StreamlinkArgumente.FuerQualitaeten(login),
            (zeile, fehlerausgabe) =>
            {
                if (fehlerausgabe)
                {
                    _logger.LogWarning("Streamlink-Abfrage ({Kanal}): {Zeile}", login, zeile);
                    return;
                }

                lock (sperre)
                    ausgabe.AppendLine(zeile);
            },
            _logger);
        await using (prozess.ConfigureAwait(false))
        {
            await prozess.Ende.WaitAsync(Abfragefrist, zeit, ct).ConfigureAwait(false);
        }

        string json;
        lock (sperre)
            json = ausgabe.ToString();
        if (string.IsNullOrWhiteSpace(json))
        {
            _logger.LogWarning("Streamlink lieferte keine Qualitäten für {Kanal} (Code {Code}).", login, await prozess.Ende.ConfigureAwait(false));
            return [];
        }

        return StreamlinkQualitaeten.AusJson(json);
    }
}
