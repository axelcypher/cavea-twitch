using System.Windows.Threading;
using Cavea.Core.Gemeinsam;
using Cavea.Core.Kanaele;
using Cavea.Core.Tracking;
using Microsoft.Extensions.Logging;

namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>
/// Hält je Tracking-Platz einen Schattenplayer und gleicht ihn entprellt mit der neuesten Zuteilung ab
/// (<see cref="SchattenplayerAbgleich"/>): Ein Kanal, der nur den Platz wechselt, läuft weiter.
/// </summary>
/// <remarks>
/// <para>
/// Gebunden an den Dispatcher, der beim Erzeugen feststeht: den der WPF-Anwendung, ohne Anwendung den des erzeugenden
/// Threads. Jeder Zugriff von einem anderen Thread wirft eine <see cref="InvalidOperationException"/>; nur
/// <see cref="DisposeAsync"/> darf von überall kommen und erledigt die Freigabe dann über den Dispatcher.
/// <see cref="StatusGeaendert"/> kommt auf dem UI-Thread.
/// </para>
/// <para>
/// Der Abgleich läuft <see cref="Ruhezeit"/> nach der letzten Zuteilung, spätestens <see cref="Hoechstwartezeit"/>
/// nach der ersten offenen. <see cref="Aktiv"/> wirkt sofort.
/// </para>
/// </remarks>
public sealed class SchattenplayerVerwaltung : ISchattenplayerVerwaltung
{
    internal static readonly TimeSpan Ruhezeit = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan Hoechstwartezeit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Freigabefrist = TimeSpan.FromSeconds(10);

    private readonly ISchattenplayerFabrik _fabrik;
    private readonly ILogger _logger;
    private readonly Dispatcher _ui;
    private readonly Entpreller _entpreller;
    private readonly Dictionary<string, Eintrag> _laufend = new(StringComparer.Ordinal);
    private readonly List<Task> _abbau = [];
    private TrackingZuteilung _ziel = TrackingZuteilung.Leer;
    private IReadOnlyDictionary<string, Kanal> _kanaele = new Dictionary<string, Kanal>();
    private IReadOnlyList<SchattenplayerStatus> _status = [];
    private bool _aktiv = true;
    private int _freigegeben;

    public SchattenplayerVerwaltung(IWebProfil profil, ILoggerFactory loggerFactory, TimeProvider zeit)
        : this(new SchattenplayerFabrik(profil, loggerFactory, zeit), loggerFactory.CreateLogger<SchattenplayerVerwaltung>(), zeit, UiThread.Ermitteln())
    {
    }

    /// <param name="ui">Dispatcher des UI-Threads, an den die Verwaltung gebunden ist.</param>
    internal SchattenplayerVerwaltung(ISchattenplayerFabrik fabrik, ILogger logger, TimeProvider zeit, Dispatcher ui)
    {
        ArgumentNullException.ThrowIfNull(fabrik);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(zeit);
        ArgumentNullException.ThrowIfNull(ui);
        _fabrik = fabrik;
        _logger = logger;
        _ui = ui;
        _entpreller = new Entpreller(Ruhezeit, Hoechstwartezeit, zeit, AbgleichEinreihen);
    }

    /// <summary>Laufende Schattenplayer nach Platz geordnet.</summary>
    /// <exception cref="InvalidOperationException">Außerhalb des UI-Threads.</exception>
    public IReadOnlyList<SchattenplayerStatus> Status
    {
        get
        {
            UiThread.Pruefen(_ui, nameof(SchattenplayerVerwaltung));
            return _status;
        }
    }

    public event EventHandler? StatusGeaendert;

    /// <summary>Standardmäßig true; die Oberfläche setzt es aus <c>Einstellungen.TrackingAktiv</c>.</summary>
    /// <exception cref="InvalidOperationException">Außerhalb des UI-Threads.</exception>
    public bool Aktiv
    {
        get
        {
            UiThread.Pruefen(_ui, nameof(SchattenplayerVerwaltung));
            return _aktiv;
        }

        set
        {
            VerwendungPruefen();
            if (_aktiv == value)
                return;
            _aktiv = value;
            _entpreller.Abbrechen();
            _logger.LogInformation("Schattenplayer {Schaltung}.", value ? "eingeschaltet" : "abgeschaltet");
            Abgleichen();
        }
    }

    /// <exception cref="InvalidOperationException">Außerhalb des UI-Threads.</exception>
    public void Anwenden(TrackingZuteilung zuteilung, IReadOnlyDictionary<string, Kanal> kanaele)
    {
        ArgumentNullException.ThrowIfNull(zuteilung);
        ArgumentNullException.ThrowIfNull(kanaele);
        VerwendungPruefen();
        _ziel = zuteilung;
        _kanaele = new Dictionary<string, Kanal>(kanaele, StringComparer.Ordinal);
        _entpreller.Anstossen();
    }

    /// <summary>
    /// Beendet alle Schattenplayer auf dem UI-Thread. Mehrfach und von jedem Thread aufrufbar; nur der erste Aufruf
    /// tut etwas, alle weiteren kehren sofort zurück.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _freigegeben, 1) != 0)
            return;
        _entpreller.Dispose();
        if (!await UiThread.FreigabeAusfuehrenAsync(_ui, AlleBeendenAsync, Freigabefrist))
            _logger.LogWarning("Die Schattenplayer ließen sich nicht auf dem UI-Thread beenden; sie enden mit dem Prozess.");
    }

    private bool Freigegeben => Volatile.Read(ref _freigegeben) != 0;

    private void VerwendungPruefen()
    {
        UiThread.Pruefen(_ui, nameof(SchattenplayerVerwaltung));
        ObjectDisposedException.ThrowIf(Freigegeben, this);
    }

    /// <summary>Kommt vom Zeitgeber des Entprellers und reiht den Abgleich auf dem UI-Thread ein.</summary>
    private void AbgleichEinreihen()
    {
        if (!_ui.HasShutdownStarted)
            _ = _ui.InvokeAsync(Abgleichen);
    }

    private async Task AlleBeendenAsync()
    {
        foreach (var kanalId in _laufend.Keys.ToList())
            Stoppen(kanalId);
        _status = [];
        await Task.WhenAll(_abbau);
    }

    private void Abgleichen()
    {
        if (Freigegeben)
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
            await player.DisposeAsync();
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Schattenplayer für {Kanal} ließ sich nicht sauber beenden.", player.Kanal.Login);
        }
    }

    private void PlayerGeaendert(object? sender, EventArgs e)
    {
        if (!Freigegeben)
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
        Ereignisse.Ausloesen(StatusGeaendert, this, _logger);
    }

    private sealed class Eintrag(ISchattenplayer player, int platz)
    {
        public ISchattenplayer Player { get; } = player;

        public int Platz { get; set; } = platz;
    }
}
