using System.ComponentModel;
using Cavea.App.Infrastruktur;
using Cavea.App.Streams;
using Cavea.Core.Kanaele;
using Cavea.Core.Yamtrack;
using Cavea.Wiedergabe.Stream;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Yamtrack;

/// <summary>
/// Verbindet den Stream-Bereich mit dem <see cref="IYamtrackScrobbler"/>: Jeder offene Stream (Stream-Tab oder
/// Kachel) ist ein eigener Player mit eigener Sitzung, unabhängig von Tracking-Plätzen und Schattenplayern. Bei jeder
/// Änderung von Wiedergabezustand, Live-Status oder offenen Streams geht ein vollständiger Stand an den Scrobbler.
/// </summary>
/// <remarks>
/// Nur auf dem UI-Thread verwenden. Der Scrobbler kehrt sofort zurück und sendet auf dem Pool; die Wiedergabe hängt
/// nie an Yamtrack.
/// </remarks>
public sealed partial class YamtrackKoordinator : ObservableObject, IDisposable
{
    /// <summary>Höchstdauer für die letzten Berichte beim Beenden; was nicht rausgeht, bleibt gespeichert.</summary>
    internal static readonly TimeSpan BeendenZeitlimit = TimeSpan.FromSeconds(3);

    private readonly StreamBereichViewModel _streams;
    private readonly ILiveStatusDienst _liveStatus;
    private readonly IYamtrackScrobbler _scrobbler;
    private readonly IUiThread _ui;
    private readonly ILogger<YamtrackKoordinator> _logger;

    // Eine Kennung je StreamViewModel: Es bleibt beim Umhängen zwischen Tab und Kachel dasselbe Objekt, also dieselbe Sitzung.
    private readonly Dictionary<StreamViewModel, string> _stellen = [];
    private bool _gestartet;
    private bool _entsorgt;

    /// <summary>Verbindet Stream-Bereich, Live-Status und Scrobbler.</summary>
    public YamtrackKoordinator(
        StreamBereichViewModel streams,
        ILiveStatusDienst liveStatus,
        IYamtrackScrobbler scrobbler,
        IUiThread ui,
        ILogger<YamtrackKoordinator> logger)
    {
        _streams = streams;
        _liveStatus = liveStatus;
        _scrobbler = scrobbler;
        _ui = ui;
        _logger = logger;
        StatusUebernehmen();
    }

    /// <summary>Kurztext für die Statusleiste, z. B. „Yamtrack: zählt 2 Streams“.</summary>
    [ObservableProperty]
    public partial string StatusText { get; private set; } = string.Empty;

    /// <summary>Ob der Status in der Statusleiste erscheint (nicht, solange Yamtrack ausgeschaltet ist).</summary>
    [ObservableProperty]
    public partial bool IstSichtbar { get; private set; }

    /// <summary>Ob der letzte Versuch scheiterte (Statusleiste hebt das hervor).</summary>
    [ObservableProperty]
    public partial bool HatFehler { get; private set; }

    /// <summary>Meldet die Ereignisse an und übergibt den ersten Stand.</summary>
    public void Starten()
    {
        if (_gestartet || _entsorgt)
            return;
        _gestartet = true;

        _streams.StreamsGeaendert += BeiStreamsGeaendert;
        _liveStatus.Geaendert += BeiLiveStatusGeaendert;
        _scrobbler.StatusGeaendert += BeiStatusGeaendert;
        Abgleichen();
        StatusUebernehmen();
    }

    /// <summary>Baut den Stand aller beobachteten Streams; UI-Thread, nach dem Abgleich in <see cref="Abgleichen"/>.</summary>
    private List<Abspielstelle> StandBauen()
    {
        var live = _liveStatus.Aktuell;
        return _stellen
            .Select(paar => new Abspielstelle(
                paar.Value,
                paar.Key.Kanal,
                Zustand(paar.Key.Zustand),
                live.GetValueOrDefault(paar.Key.Kanal.Id) ?? paar.Key.Live))
            .ToList();
    }

    /// <summary>Übersetzt den Wiedergabezustand; stumm oder unsichtbar spielt ein Stream trotzdem.</summary>
    internal static Abspielzustand Zustand(WiedergabeZustand zustand) => zustand switch
    {
        WiedergabeZustand.Spielt => Abspielzustand.Spielt,
        WiedergabeZustand.Puffert => Abspielzustand.Puffert,
        _ => Abspielzustand.Steht,
    };

    /// <summary>
    /// Beim Herunterfahren: schließt alle Sitzungen mit einem letzten Bericht und sendet höchstens
    /// <see cref="BeendenZeitlimit"/> lang; der Rest bleibt für den nächsten Start gespeichert.
    /// </summary>
    public async Task BeendenAsync()
    {
        Dispose();
        using var zeitlimit = new CancellationTokenSource(BeendenZeitlimit);
        try
        {
            await _scrobbler.BeendenAsync(zeitlimit.Token);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Yamtrack: Senden beim Beenden nach {Sekunden} s abgebrochen.", BeendenZeitlimit.TotalSeconds);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_entsorgt)
            return;
        _entsorgt = true;
        if (!_gestartet)
            return;

        _streams.StreamsGeaendert -= BeiStreamsGeaendert;
        _liveStatus.Geaendert -= BeiLiveStatusGeaendert;
        _scrobbler.StatusGeaendert -= BeiStatusGeaendert;
        foreach (var stream in _stellen.Keys)
            stream.PropertyChanged -= BeiStreamGeaendert;
        _stellen.Clear();
    }

    /// <summary>Gleicht die beobachteten Streams ab und übergibt den Stand; UI-Thread.</summary>
    internal void Abgleichen()
    {
        if (_entsorgt)
            return;

        var offen = _streams.AlleStreams.ToHashSet();
        foreach (var weg in _stellen.Keys.Where(s => !offen.Contains(s)).ToList())
        {
            weg.PropertyChanged -= BeiStreamGeaendert;
            _stellen.Remove(weg);
        }

        foreach (var neu in offen.Where(s => !_stellen.ContainsKey(s)))
        {
            _stellen[neu] = $"stream-{Guid.NewGuid():N}";
            neu.PropertyChanged += BeiStreamGeaendert;
        }

        try
        {
            _scrobbler.Abgleichen(StandBauen());
        }
        catch (Exception ex)
        {
            // Yamtrack darf Wiedergabe und Oberfläche nie stören.
            _logger.LogError(ex, "Yamtrack-Abgleich ist fehlgeschlagen.");
        }
    }

    private void BeiStreamsGeaendert(object? sender, EventArgs e) => Abgleichen();

    private void BeiStreamGeaendert(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StreamViewModel.Zustand) or nameof(StreamViewModel.Live))
            Abgleichen();
    }

    private void BeiLiveStatusGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(Abgleichen);

    private void BeiStatusGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(StatusUebernehmen);

    private void StatusUebernehmen()
    {
        var status = _scrobbler.Status;
        StatusText = status.Text;
        IstSichtbar = status.Zustand != YamtrackZustand.Aus;
        HatFehler = status.Zustand == YamtrackZustand.Fehler;
    }
}
