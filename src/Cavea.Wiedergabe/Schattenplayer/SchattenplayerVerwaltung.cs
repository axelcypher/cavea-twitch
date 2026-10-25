using Cavea.Core.Kanaele;
using Cavea.Core.Tracking;
using Microsoft.Extensions.Logging;

namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>
/// Hält je Tracking-Platz einen Schattenplayer und gleicht ihn entprellt mit der neuesten Zuteilung ab
/// (<see cref="SchattenplayerAbgleich"/>): Ein Kanal, der nur den Platz wechselt, läuft weiter.
/// </summary>
/// <remarks>
/// Nur auf dem UI-Thread verwenden; <see cref="StatusGeaendert"/> kommt dort. Der Abgleich läuft
/// <see cref="Ruhezeit"/> nach der letzten Zuteilung, spätestens <see cref="Hoechstwartezeit"/> nach der ersten offenen.
/// <see cref="Aktiv"/> wirkt sofort.
/// </remarks>
public sealed class SchattenplayerVerwaltung : ISchattenplayerVerwaltung
{
    internal static readonly TimeSpan Ruhezeit = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan Hoechstwartezeit = TimeSpan.FromSeconds(10);

    private readonly ISchattenplayerFabrik _fabrik;
    private readonly ILogger _logger;
    private readonly Entpreller _entpreller;
    private readonly Dictionary<string, Eintrag> _laufend = new(StringComparer.Ordinal);
    private readonly List<Task> _abbau = [];
    private volatile SynchronizationContext? _ui;
    private TrackingZuteilung _ziel = TrackingZuteilung.Leer;
    private IReadOnlyDictionary<string, Kanal> _kanaele = new Dictionary<string, Kanal>();
    private IReadOnlyList<SchattenplayerStatus> _status = [];
    private bool _aktiv = true;
    private bool _freigegeben;

    public SchattenplayerVerwaltung(IWebProfil profil, ILoggerFactory loggerFactory, TimeProvider zeit)
        : this(new SchattenplayerFabrik(profil, loggerFactory, zeit), loggerFactory.CreateLogger<SchattenplayerVerwaltung>(), zeit)
    {
    }

    /// <param name="ui">Kontext des UI-Threads; ohne Angabe der des ersten Aufrufs.</param>
    internal SchattenplayerVerwaltung(ISchattenplayerFabrik fabrik, ILogger logger, TimeProvider zeit, SynchronizationContext? ui = null)
    {
        ArgumentNullException.ThrowIfNull(fabrik);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(zeit);
        _fabrik = fabrik;
        _logger = logger;
        _ui = ui;
        _entpreller = new Entpreller(Ruhezeit, Hoechstwartezeit, zeit, () => _ui?.Post(_ => Abgleichen(), null));
    }

    /// <summary>Laufende Schattenplayer nach Platz geordnet.</summary>
    public IReadOnlyList<SchattenplayerStatus> Status => _status;

    public event EventHandler? StatusGeaendert;

    /// <summary>Standardmäßig true; die Oberfläche setzt es aus <c>Einstellungen.TrackingAktiv</c>.</summary>
    public bool Aktiv
    {
        get => _aktiv;
        set
        {
            ObjectDisposedException.ThrowIf(_freigegeben, this);
            if (_aktiv == value)
                return;
            _aktiv = value;
            UiThreadMerken();
            _entpreller.Abbrechen();
            _logger.LogInformation("Schattenplayer {Schaltung}.", value ? "eingeschaltet" : "abgeschaltet");
            Abgleichen();
        }
    }

    public void Anwenden(TrackingZuteilung zuteilung, IReadOnlyDictionary<string, Kanal> kanaele)
    {
        ArgumentNullException.ThrowIfNull(zuteilung);
        ArgumentNullException.ThrowIfNull(kanaele);
        ObjectDisposedException.ThrowIf(_freigegeben, this);
        UiThreadMerken();
        _ziel = zuteilung;
        _kanaele = new Dictionary<string, Kanal>(kanaele, StringComparer.Ordinal);
        _entpreller.Anstossen();
    }

    /// <summary>Beendet alle Schattenplayer.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_freigegeben)
            return;
        _freigegeben = true;
        _entpreller.Dispose();
        foreach (var kanalId in _laufend.Keys.ToList())
            Stoppen(kanalId);
        _status = [];
        await Task.WhenAll(_abbau).ConfigureAwait(true);
    }

    private void UiThreadMerken() =>
        _ui ??= SynchronizationContext.Current
            ?? throw new InvalidOperationException("Die Schattenplayer-Verwaltung ist nur auf dem UI-Thread zu verwenden.");

    private void Abgleichen()
    {
        if (_freigegeben)
            return;

        var laufend = _laufend.ToDictionary(e => e.Key, e => e.Value.Platz, StringComparer.Ordinal);
        var kanaele = _kanaele;
        var ergebnis = SchattenplayerAbgleich.Berechnen(laufend, _aktiv ? _ziel : TrackingZuteilung.Leer, kanaele.ContainsKey);

        foreach (var kanalId in ergebnis.Stoppen)
            Stoppen(kanalId);
        foreach (var (kanalId, platz) in ergebnis.Behalten)
            _laufend[kanalId].Platz = platz;
        foreach (var (kanalId, platz) in ergebnis.Starten)
            Starten(kanaele[kanalId], platz);

        StatusAktualisieren();
    }

    private void Starten(Kanal kanal, int platz)
    {
        ISchattenplayer player;
        try
        {
            player = _fabrik.Erzeugen(kanal);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Schattenplayer für {Kanal} ließ sich nicht anlegen.", kanal.Login);
            return;
        }

        _laufend[kanal.Id] = new Eintrag(player, platz);
        player.Geaendert += PlayerGeaendert;
        _logger.LogInformation("Schattenplayer für {Kanal} startet auf Platz {Platz}.", kanal.Login, platz);
        player.Starten();
    }

    private void Stoppen(string kanalId)
    {
        if (!_laufend.Remove(kanalId, out var eintrag))
            return;
        eintrag.Player.Geaendert -= PlayerGeaendert;
        _logger.LogInformation("Schattenplayer für {Kanal} stoppt.", eintrag.Player.Kanal.Login);
        _abbau.RemoveAll(aufgabe => aufgabe.IsCompleted);
        _abbau.Add(AbbauenAsync(eintrag.Player));
    }

    private async Task AbbauenAsync(ISchattenplayer player)
    {
        try
        {
            await player.DisposeAsync().ConfigureAwait(true);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Schattenplayer für {Kanal} ließ sich nicht sauber beenden.", player.Kanal.Login);
        }
    }

    private void PlayerGeaendert(object? sender, EventArgs e)
    {
        if (!_freigegeben)
            StatusAktualisieren();
    }

    private void StatusAktualisieren()
    {
        var neu = _laufend.Values
            .OrderBy(eintrag => eintrag.Platz)
            .Select(eintrag => new SchattenplayerStatus(
                eintrag.Player.Kanal,
                eintrag.Platz,
                eintrag.Player.Zustand,
                eintrag.Player.MinutenGezaehlt,
                eintrag.Player.LetzteMinute,
                eintrag.Player.Fehlermeldung))
            .ToList();
        if (neu.SequenceEqual(_status))
            return;

        _status = neu;
        try
        {
            StatusGeaendert?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Ein Empfänger von StatusGeaendert ist fehlgeschlagen.");
        }
    }

    private sealed class Eintrag(ISchattenplayer player, int platz)
    {
        public ISchattenplayer Player { get; } = player;

        public int Platz { get; set; } = platz;
    }
}
