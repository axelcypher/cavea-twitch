using System.Net.Http;
using Cavea.App.Infrastruktur;
using Cavea.App.Streams;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Core.Tracking;
using Cavea.Core.Twitch;
using Cavea.Wiedergabe.Schattenplayer;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Tracking;

/// <summary>
/// Verbindet Oberfläche und Schattenplayer: baut bei jeder relevanten Änderung die <see cref="TrackingLage"/>
/// (offene Streams, Vordergrund, Session-Vorrang, Rangfolge, Live-Kanäle), lässt den <see cref="ITrackingPlaner"/>
/// planen und wendet die Zuteilung auf dem UI-Thread an. Liefert den Text für die Statusleiste und die
/// Tracking-Abzeichen an den Streams.
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden; Ereignisse aus Core werden hierher gebracht.</remarks>
public sealed partial class TrackingKoordinator : ObservableObject, IDisposable
{
    private readonly StreamBereichViewModel _streams;
    private readonly SessionVorrang _vorrang;
    private readonly IKanalliste _kanalliste;
    private readonly ILiveStatusDienst _liveStatus;
    private readonly IEinstellungen _einstellungen;
    private readonly ITrackingPlaner _planer;
    private readonly ISchattenplayerVerwaltung _verwaltung;
    private readonly IUiThread _ui;
    private readonly ILogger<TrackingKoordinator> _logger;
    private HashSet<string> _beobachtet = [];
    private TrackingZuteilung? _angewendet;
    private bool _geplant;
    private bool _gestartet;
    private bool _entsorgt;
    private bool _schattenplayerFreigegeben;

    /// <summary>Verbindet die Dienste für Tracking-Plätze und Rangfolge.</summary>
    public TrackingKoordinator(
        StreamBereichViewModel streams,
        SessionVorrang vorrang,
        IKanalliste kanalliste,
        ILiveStatusDienst liveStatus,
        IEinstellungen einstellungen,
        ITrackingPlaner planer,
        ISchattenplayerVerwaltung verwaltung,
        IUiThread ui,
        ILogger<TrackingKoordinator> logger)
    {
        _streams = streams;
        _vorrang = vorrang;
        _kanalliste = kanalliste;
        _liveStatus = liveStatus;
        _einstellungen = einstellungen;
        _planer = planer;
        _verwaltung = verwaltung;
        _ui = ui;
        _logger = logger;
    }

    /// <summary>Text für die Statusleiste, z. B. „Platz 1: X – zählt (12 min) · Platz 2: Y – startet“.</summary>
    [ObservableProperty]
    public partial string StatusText { get; private set; } = "Tracking: kein Stream offen";

    /// <summary>Zuletzt angewendete Zuteilung.</summary>
    [ObservableProperty]
    public partial TrackingZuteilung Zuteilung { get; private set; } = TrackingZuteilung.Leer;

    /// <summary>Meldet alle Ereignisse an und wendet die erste Zuteilung an.</summary>
    public void Starten()
    {
        if (_gestartet || _entsorgt)
            return;
        _gestartet = true;

        _streams.StreamsGeaendert += BeiStreamsGeaendert;
        _kanalliste.Geaendert += BeiHintergrundAenderung;
        _liveStatus.Geaendert += BeiHintergrundAenderung;
        _einstellungen.Geaendert += BeiEinstellungenGeaendert;
        _verwaltung.StatusGeaendert += BeiStatusGeaendert;

        _verwaltung.Aktiv = _einstellungen.Aktuell.TrackingAktiv;
        Aktualisieren(erzwingen: true);
    }

    /// <summary>Baut die Tracking-Lage aus dem aktuellen Zustand der Oberfläche und der Dienste.</summary>
    public TrackingLage LageBauen()
    {
        var streams = _streams.AlleStreams.ToList();
        var offene = streams.Select(s => s.Kanal.Id).Distinct(StringComparer.Ordinal).ToList();

        // Live laut Live-Status-Dienst; ein Stream, den mpv gerade abspielt, ist es offensichtlich auch.
        var live = _liveStatus.Aktuell.Values.Where(s => s.IstLive).Select(s => s.KanalId)
            .Concat(streams.Where(s => s.ZeigtBild).Select(s => s.Kanal.Id))
            .ToHashSet(StringComparer.Ordinal);

        return new TrackingLage(
            offene,
            _streams.VordergrundStream?.Kanal.Id,
            _einstellungen.Aktuell.VordergrundPlatzAktiv,
            _vorrang.KanalId,
            _kanalliste.Eintraege.Select(k => k.Id).ToList(),
            live);
    }

    /// <summary>Gibt die Schattenplayer frei (WebView2, daher auf dem UI-Thread aufrufen).</summary>
    public async Task SchattenplayerFreigebenAsync()
    {
        Dispose();
        if (_schattenplayerFreigegeben)
            return;
        _schattenplayerFreigegeben = true;
        await _verwaltung.DisposeAsync();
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
        _kanalliste.Geaendert -= BeiHintergrundAenderung;
        _liveStatus.Geaendert -= BeiHintergrundAenderung;
        _einstellungen.Geaendert -= BeiEinstellungenGeaendert;
        _verwaltung.StatusGeaendert -= BeiStatusGeaendert;
    }

    /// <summary>Formuliert den Zustand eines Schattenplayers knapp.</summary>
    internal static string ZustandText(SchattenplayerStatus status) => status.Zustand switch
    {
        SchattenplayerZustand.Startet => "startet",
        SchattenplayerZustand.Zaehlt => $"zählt ({status.MinutenGezaehlt} min)",
        SchattenplayerZustand.ZaehltNicht => "zählt nicht",
        SchattenplayerZustand.Fehler => $"Fehler: {status.Fehlermeldung ?? "unbekannt"}",
        _ => string.Empty,
    };

    /// <summary>Plant neu, wendet die Zuteilung an und aktualisiert die Anzeige; UI-Thread.</summary>
    internal void Aktualisieren(bool erzwingen = false)
    {
        _geplant = false;
        if (_entsorgt)
            return;

        try
        {
            BeobachtenAbgleichen();
            var zuteilung = _planer.Planen(LageBauen());
            if (erzwingen || zuteilung != _angewendet)
            {
                var kanaele = _streams.AlleStreams.Select(s => s.Kanal)
                    .Concat(_kanalliste.Eintraege)
                    .DistinctBy(k => k.Id)
                    .Where(k => zuteilung.Kanaele.Contains(k.Id))
                    .ToDictionary(k => k.Id);
                _verwaltung.Anwenden(zuteilung, kanaele);
                _angewendet = zuteilung;
                Zuteilung = zuteilung;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _logger.LogError(ex, "Tracking-Zuteilung ließ sich nicht anwenden.");
        }

        StatusAktualisieren();
    }

    private void Anstossen()
    {
        if (_geplant || _entsorgt)
            return;
        _geplant = true;
        _ui.Einreihen(() => Aktualisieren());
    }

    private void BeiStreamsGeaendert(object? sender, EventArgs e) => Anstossen();

    private void BeiHintergrundAenderung(object? sender, EventArgs e) => _ui.Ausfuehren(Anstossen);

    private void BeiEinstellungenGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(() =>
    {
        if (_entsorgt)
            return;

        var aktiv = _einstellungen.Aktuell.TrackingAktiv;
        if (_verwaltung.Aktiv != aktiv)
        {
            _verwaltung.Aktiv = aktiv;
            Aktualisieren(erzwingen: true);
            return;
        }

        Anstossen();
    });

    private void BeiStatusGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(StatusAktualisieren);

    private void BeobachtenAbgleichen()
    {
        var kanalliste = _kanalliste.Eintraege.Select(k => k.Id).ToHashSet(StringComparer.Ordinal);
        var ausserhalb = _streams.AlleStreams
            .Select(s => s.Kanal.Id)
            .Where(id => !kanalliste.Contains(id))
            .ToHashSet(StringComparer.Ordinal);

        if (ausserhalb.SetEquals(_beobachtet))
            return;

        var neu = ausserhalb.Except(_beobachtet).Any();
        _beobachtet = ausserhalb;
        _liveStatus.Beobachten([.. ausserhalb]);

        // Neu beobachtete Kanäle sofort abfragen, damit ihr Schattenplayer nicht bis zum nächsten Intervall wartet.
        if (neu)
            SofortAbfragenAsync().OhneWarten(_logger, "Live-Status abfragen");
    }

    // Ohne Netz oder Anmeldung bleibt es beim nächsten regulären Intervall; das ist kein Fehler für die Anzeige.
    private async Task SofortAbfragenAsync()
    {
        try
        {
            await _liveStatus.AktualisierenAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is TwitchFehler or HttpRequestException)
        {
            _logger.LogWarning(ex, "Live-Status ließ sich nicht sofort abfragen.");
        }
    }

    private void StatusAktualisieren()
    {
        if (_entsorgt)
            return;

        var status = _verwaltung.Status;
        if (!_verwaltung.Aktiv)
            StatusText = "Tracking aus";
        else if (status.Count == 0)
            StatusText = _streams.HatTabs ? "Tracking: kein offener Stream ist live" : "Tracking: kein Stream offen";
        else
            StatusText = string.Join(" · ", status.OrderBy(s => s.Platz).Select(s => $"Platz {s.Platz}: {s.Kanal.Anzeigename} – {ZustandText(s)}"));

        foreach (var stream in _streams.AlleStreams)
        {
            var eigener = _verwaltung.Aktiv ? status.FirstOrDefault(s => s.Kanal.Id == stream.Kanal.Id) : null;
            stream.TrackingPlatz = eigener?.Platz;
            stream.TrackingZustand = eigener?.Zustand;
            stream.TrackingText = eigener is null ? null : $"Platz {eigener.Platz} · {ZustandText(eigener)}";
        }
    }
}
