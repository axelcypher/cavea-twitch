using Cavea.App.Infrastruktur;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Streams;

/// <summary>
/// Autostart: Geht ein Kanal der Kanalliste mit Autostart live, öffnet der Stream-Bereich seinen Stream als Tab im
/// Hintergrund (<see cref="StreamBereichViewModel.AutomatischOeffnen"/>), stumm, wenn
/// <see cref="Einstellungen.AutostartStumm"/> es verlangt.
/// </summary>
/// <remarks>
/// Es zählt nur ein Wechsel von offline zu live, den Cavea selbst zwischen zwei Abfragen des Live-Status sieht. Wer beim
/// Start, nach dem Anmelden oder beim Einschalten des Autostarts schon live ist, wird nicht geöffnet; ein geschlossener
/// Stream bleibt zu, solange der Kanal live bleibt.
/// Nur auf dem UI-Thread verwenden; <see cref="ILiveStatusDienst.Geaendert"/> wird hierher gebracht.
/// </remarks>
public sealed class AutostartKoordinator : IDisposable
{
    private readonly StreamBereichViewModel _streams;
    private readonly IKanalliste _kanalliste;
    private readonly ILiveStatusDienst _liveStatus;
    private readonly IEinstellungen _einstellungen;
    private readonly IUiThread _ui;
    private readonly ILogger<AutostartKoordinator> _logger;

    // Kanäle, die bei der letzten Abfrage bekannt offline waren; nur von hier aus kann einer „live gehen“.
    private HashSet<string> _offline = [];
    private bool _gestartet;
    private bool _entsorgt;

    /// <summary>Verbindet Live-Status, Kanalliste und Stream-Bereich.</summary>
    public AutostartKoordinator(
        StreamBereichViewModel streams,
        IKanalliste kanalliste,
        ILiveStatusDienst liveStatus,
        IEinstellungen einstellungen,
        IUiThread ui,
        ILogger<AutostartKoordinator> logger)
    {
        _streams = streams;
        _kanalliste = kanalliste;
        _liveStatus = liveStatus;
        _einstellungen = einstellungen;
        _ui = ui;
        _logger = logger;
    }

    /// <summary>Merkt sich den aktuellen Live-Status als Ausgangslage und meldet die Änderungen an.</summary>
    public void Starten()
    {
        if (_gestartet || _entsorgt)
            return;
        _gestartet = true;
        _offline = OfflineKanaele(_liveStatus.Aktuell);
        _liveStatus.Geaendert += BeiLiveStatusGeaendert;
    }

    /// <inheritdoc />
    /// <remarks>Löst nur das Ereignis; darf auf jedem Thread laufen und mehrfach kommen.</remarks>
    public void Dispose()
    {
        if (_entsorgt)
            return;
        _entsorgt = true;
        if (_gestartet)
            _liveStatus.Geaendert -= BeiLiveStatusGeaendert;
        _gestartet = false;
    }

    private void BeiLiveStatusGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(Abgleichen);

    private void Abgleichen()
    {
        if (!_gestartet)
            return;

        var aktuell = _liveStatus.Aktuell;
        var bisherOffline = _offline;
        _offline = OfflineKanaele(aktuell);

        var autostart = _kanalliste.Autostart;
        if (autostart.Count == 0)
            return;

        // In Rangfolge: Gehen mehrere Kanäle zugleich live, stehen ihre Tabs in dieser Reihenfolge.
        var stumm = _einstellungen.Aktuell.AutostartStumm;
        foreach (var kanal in _kanalliste.Eintraege)
        {
            if (!autostart.Contains(kanal.Id) || !bisherOffline.Contains(kanal.Id)
                || !aktuell.TryGetValue(kanal.Id, out var status) || !status.IstLive)
                continue;

            _logger.LogInformation("{Kanal} ist live gegangen; der Autostart öffnet den Stream (stumm: {Stumm}).", kanal.Login, stumm);
            _streams.AutomatischOeffnen(kanal, stumm);
        }
    }

    private static HashSet<string> OfflineKanaele(IReadOnlyDictionary<string, LiveStatus> status) =>
        status.Values.Where(s => !s.IstLive).Select(s => s.KanalId).ToHashSet(StringComparer.Ordinal);
}
