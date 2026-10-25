using System.Collections.Frozen;
using System.Threading.Channels;
using Cavea.Core.Gemeinsam;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Kanaele;

/// <summary>
/// Fragt minütlich per Helix ab, welche Kanäle der Kanalliste und welche beobachteten Kanäle live sind.
/// Änderungen der Kanalliste, der Beobachtung oder der Anmeldung lösen sofort eine Abfrage aus.
/// </summary>
/// <remarks>Ohne Anmeldung fragt der Dienst nicht ab und kennt keinen Status.</remarks>
internal sealed class LiveStatusDienst : ILiveStatusDienst
{
    internal static readonly TimeSpan Intervall = TimeSpan.FromSeconds(60);

    /// <summary>Protokolleintrag (Trace), sobald die Schleife ohne ausstehenden Anlass auf den nächsten wartet.</summary>
    internal static readonly EventId Leerlauf = new(1, "LiveStatusLeerlauf");

    private static readonly IReadOnlyDictionary<string, LiveStatus> Leer = FrozenDictionary<string, LiveStatus>.Empty;

    private readonly IHelixClient _helix;
    private readonly IKanalliste _kanalliste;
    private readonly ITwitchAnmeldung _anmeldung;
    private readonly TimeProvider _zeit;
    private readonly ILogger<LiveStatusDienst> _logger;
    private readonly Lock _sperre = new();
    private readonly SemaphoreSlim _abfrageSperre = new(1, 1);

    // Weckruf für die Abfrageschleife; mehrere Anlässe kurz hintereinander ergeben eine Abfrage.
    private readonly Channel<bool> _wecker = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    private IReadOnlyDictionary<string, LiveStatus> _aktuell = Leer;
    private FrozenSet<string> _beobachtet = FrozenSet<string>.Empty;
    private CancellationTokenSource? _abbruch;
    private Task _schleife = Task.CompletedTask;
    private Task _takt = Task.CompletedTask;
    private bool _verworfen;

    public LiveStatusDienst(
        IHelixClient helix,
        IKanalliste kanalliste,
        ITwitchAnmeldung anmeldung,
        TimeProvider zeit,
        ILogger<LiveStatusDienst> logger)
    {
        _helix = helix;
        _kanalliste = kanalliste;
        _anmeldung = anmeldung;
        _zeit = zeit;
        _logger = logger;
        _kanalliste.Geaendert += AnlassEingetreten;
        _anmeldung.ZugangGeaendert += AnlassEingetreten;
    }

    public IReadOnlyDictionary<string, LiveStatus> Aktuell => Volatile.Read(ref _aktuell);

    public event EventHandler? Geaendert;

    public void Starten()
    {
        lock (_sperre)
        {
            ObjectDisposedException.ThrowIf(_verworfen, this);
            if (_abbruch is not null)
                return;
            _abbruch = new CancellationTokenSource();
            var ct = _abbruch.Token;

            // Die erste Abfrage steht schon an, wenn die Schleife beginnt; der Takt zählt ab jetzt.
            Wecken();
            var takt = new PeriodicTimer(Intervall, _zeit);
            _schleife = Task.Run(() => SchleifeAsync(ct), CancellationToken.None);
            _takt = Task.Run(() => TaktAsync(takt, ct), CancellationToken.None);
        }
    }

    public void Beobachten(IEnumerable<string> kanalIds)
    {
        ArgumentNullException.ThrowIfNull(kanalIds);
        var neu = kanalIds.Where(id => !string.IsNullOrWhiteSpace(id)).ToFrozenSet(StringComparer.Ordinal);
        lock (_sperre)
        {
            if (neu.SetEquals(_beobachtet))
                return;
            _beobachtet = neu;
        }

        Wecken();
    }

    /// <exception cref="TwitchFehler">Wenn Twitch nicht antwortet; der bisherige Status bleibt dann stehen.</exception>
    public async Task AktualisierenAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_verworfen, this);
        await AbfragenAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? abbruch;
        lock (_sperre)
        {
            if (_verworfen)
                return;
            _verworfen = true;
            abbruch = _abbruch;
        }

        _kanalliste.Geaendert -= AnlassEingetreten;
        _anmeldung.ZugangGeaendert -= AnlassEingetreten;
        _wecker.Writer.TryComplete();
        if (abbruch is null)
            return;

        await abbruch.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(_schleife, _takt).ConfigureAwait(false);
        abbruch.Dispose();
    }

    private void AnlassEingetreten(object? sender, EventArgs e) => Wecken();

    private void Wecken() => _wecker.Writer.TryWrite(true);

    private async Task TaktAsync(PeriodicTimer takt, CancellationToken ct)
    {
        using (takt)
        {
            try
            {
                while (await takt.WaitForNextTickAsync(ct).ConfigureAwait(false))
                    Wecken();
            }
            catch (OperationCanceledException)
            {
                // Beendet.
            }
        }
    }

    private async Task SchleifeAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                if (!_wecker.Reader.TryRead(out _))
                {
                    // Erst melden, wenn wirklich kein Anlass mehr aussteht: Alles, was vorher geweckt hat, ist abgefragt.
                    _logger.LogTrace(Leerlauf, "Live-Status wartet auf den nächsten Anlass.");
                    if (!await _wecker.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
                        return;
                    continue;
                }

                try
                {
                    await AbfragenAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // Der nächste Takt versucht es erneut.
                    _logger.LogWarning(ex, "Der Live-Status konnte nicht abgefragt werden.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Beendet.
        }
    }

    private async Task AbfragenAsync(CancellationToken ct)
    {
        await _abfrageSperre.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_anmeldung.Zustand != AnmeldeZustand.Angemeldet)
            {
                Uebernehmen(Leer);
                return;
            }

            FrozenSet<string> beobachtet;
            lock (_sperre)
                beobachtet = _beobachtet;

            var ids = _kanalliste.Eintraege.Select(k => k.Id).Concat(beobachtet).Distinct(StringComparer.Ordinal).ToList();
            if (ids.Count == 0)
            {
                Uebernehmen(Leer);
                return;
            }

            var status = await _helix.LiveStatusAsync(ids, ct).ConfigureAwait(false);
            Uebernehmen(status.ToFrozenDictionary(s => s.KanalId, StringComparer.Ordinal));
        }
        finally
        {
            _abfrageSperre.Release();
        }
    }

    /// <summary>Setzt den neuen Stand und meldet <see cref="Geaendert"/> nur, wenn sich wirklich etwas geändert hat.</summary>
    private void Uebernehmen(IReadOnlyDictionary<string, LiveStatus> neu)
    {
        var bisher = Aktuell;
        var gleich = bisher.Count == neu.Count
            && neu.All(eintrag => bisher.TryGetValue(eintrag.Key, out var alt) && alt == eintrag.Value);
        if (gleich)
            return;

        Volatile.Write(ref _aktuell, neu);
        Ereignisse.Ausloesen(Geaendert, this, _logger);
    }
}
