using System.Collections.ObjectModel;
using Cavea.App.Gemeinsam;
using Cavea.App.Infrastruktur;
using Cavea.Core.Einstellungen;
using Cavea.Core.Gemeinsam;
using Cavea.Core.Kanaele;
using Cavea.Wiedergabe.Stream;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Streams;

/// <summary>
/// Stream-Tabs und Multiview: Öffnen, Zusammenziehen, Lösen, Schließen, Auswahl, Ton und Sichtbarkeit. Nur der
/// Stream im Vordergrund bzw. die ausgewählte Kachel des Vordergrund-Tabs hat Ton; nur der Vordergrund-Tab ist sichtbar.
/// </summary>
/// <remarks>
/// Nur auf dem UI-Thread verwenden. Das Herunterfahren gibt den Bereich ausdrücklich auf dem UI-Thread frei; der
/// zweite Aufruf von <see cref="DisposeAsync"/> (durch den DI-Container auf einem Pool-Thread) wartet nur noch
/// laufende Freigaben ab und rührt nichts an, was an die Oberfläche gebunden ist.
/// </remarks>
public sealed partial class StreamBereichViewModel : ObservableObject, IStreamUmgebung, IStreamTabUmgebung, IKanalOeffner, IAsyncDisposable
{
    /// <summary>
    /// Mindestabstand zwischen zwei Neustarts derselben Wiedergabe, die „offline“ meldet, während Twitch den Kanal als
    /// live führt; so viel Zeit liegt auch zwischen zwei Abfragen des Live-Status.
    /// </summary>
    public static readonly TimeSpan LiveNeustartAbstand = TimeSpan.FromSeconds(60);

    private readonly IStreamWiedergabeFabrik _fabrik;
    private readonly IMpvFensterFabrik _fensterFabrik;
    private readonly IEinstellungen _einstellungen;
    private readonly ILiveStatusDienst _liveStatus;
    private readonly SessionVorrang _vorrang;
    private readonly IDialogDienst _dialoge;
    private readonly IUiThread _ui;
    private readonly TimeProvider _zeit;
    private readonly ILogger<StreamBereichViewModel> _logger;
    private readonly HashSet<Task> _laufendeFreigaben = [];
    private readonly Dictionary<StreamViewModel, DateTimeOffset> _letzteLiveNeustarts = [];
    private StreamViewModel? _letzterVordergrund;
    private bool _gestartet;
    private int _entsorgt;
    private int _sammelTiefe;
    private bool _aenderungenAusstehend;

    /// <summary>Initialisiert die Verwaltung der Stream-Tabs.</summary>
    public StreamBereichViewModel(
        IStreamWiedergabeFabrik fabrik,
        IMpvFensterFabrik fensterFabrik,
        IEinstellungen einstellungen,
        ILiveStatusDienst liveStatus,
        SessionVorrang vorrang,
        IDialogDienst dialoge,
        IUiThread ui,
        TimeProvider zeit,
        ILogger<StreamBereichViewModel> logger)
    {
        _fabrik = fabrik;
        _fensterFabrik = fensterFabrik;
        _einstellungen = einstellungen;
        _liveStatus = liveStatus;
        _vorrang = vorrang;
        _dialoge = dialoge;
        _ui = ui;
        _zeit = zeit;
        _logger = logger;
    }

    /// <summary>Der Stream im Vordergrund bzw. die ausgewählte Kachel hat gewechselt.</summary>
    public event EventHandler? VordergrundGeaendert;

    /// <summary>Etwas Tracking-Relevantes hat sich geändert: Tabs, Kacheln, Auswahl oder ob ein Stream ein Bild zeigt.</summary>
    public event EventHandler? StreamsGeaendert;

    /// <summary>Der Stream eines Kanals wurde geschlossen.</summary>
    public event EventHandler<Kanal>? StreamGeschlossen;

    /// <summary>Der Nutzer möchte das Kanalpunkte-Popout eines Kanals sehen.</summary>
    public event EventHandler<Kanal>? KanalpunkteAngefordert;

    /// <summary>Geöffnete Tabs des Bereichs.</summary>
    public ObservableCollection<StreamTabViewModel> Tabs { get; } = [];

    /// <summary>Aktuell ausgewählter Tab des Bereichs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HatTabs), nameof(VordergrundStream))]
    public partial StreamTabViewModel? AktiverTab { get; set; }

    /// <summary>Vollbild: Stream-Tabs und Seitenleiste sind ausgeblendet.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(VollbildBeendenCommand))]
    public partial bool IstVollbild { get; set; }

    /// <summary>Gibt an, ob ein Tab im Bereich vorhanden ist.</summary>
    public bool HatTabs => Tabs.Count > 0;

    /// <summary>Stream im Vordergrund; bei Multiview die ausgewählte Kachel.</summary>
    public StreamViewModel? VordergrundStream => AktiverTab?.AusgewaehlterStream;

    /// <summary>Kanal des Streams im Vordergrund; null ohne offenen Stream.</summary>
    public Kanal? VordergrundKanal => VordergrundStream?.Kanal;

    /// <summary>Alle offenen Streams in Tab-Reihenfolge (Kacheln eines Multiviews in ihrer Reihenfolge).</summary>
    public IEnumerable<StreamViewModel> AlleStreams => Tabs.SelectMany(t => t.Streams);

    /// <summary>Meldet die Ereignisse von Live-Status und Session-Vorrang an.</summary>
    public void Starten()
    {
        if (_gestartet)
            return;
        _gestartet = true;
        _liveStatus.Geaendert += BeiLiveStatusGeaendert;
        _vorrang.Geaendert += BeiVorrangGeaendert;
    }

    /// <summary>Öffnet den Kanal in einem neuen Stream-Tab oder aktiviert seinen vorhandenen Tab bzw. seine Kachel.</summary>
    public void Oeffnen(Kanal kanal)
    {
        ArgumentNullException.ThrowIfNull(kanal);
        using var sammlung = Sammeln();
        if (StreamFuer(kanal.Id) is { } vorhanden)
        {
            var tab = TabVon(vorhanden)!;
            tab.AusgewaehlterStream = vorhanden;
            AktiverTab = tab;
            Aenderungen();
            return;
        }

        if (StreamErzeugen(kanal, fehlerZeigen: true) is not { } stream)
            return;

        var neuerTab = new StreamTabViewModel(stream, _einstellungen.Aktuell.StandardLayout, this);
        Tabs.Add(neuerTab);
        AktiverTab = neuerTab;
        stream.Starten();
        Aenderungen();
    }

    void IKanalOeffner.Oeffnen(Kanal kanal) => Oeffnen(kanal);

    /// <summary>
    /// Autostart: öffnet den Kanal in einem neuen Stream-Tab am Ende der Tab-Leiste, ohne den Vordergrund zu wechseln;
    /// nur wenn noch kein Tab offen ist, kommt er nach vorn. Ist der Kanal schon offen, passiert nichts.
    /// </summary>
    /// <param name="kanal">Der Kanal, der gerade live gegangen ist.</param>
    /// <param name="stumm">Ob der Stream stummgeschaltet beginnt.</param>
    /// <remarks>Fehler landen nur im Log: Ein Dialog, der ungefragt aufgeht, wäre schlimmer als ein fehlender Tab.</remarks>
    public void AutomatischOeffnen(Kanal kanal, bool stumm)
    {
        ArgumentNullException.ThrowIfNull(kanal);
        if (Volatile.Read(ref _entsorgt) != 0 || StreamFuer(kanal.Id) is not null)
            return;
        if (StreamErzeugen(kanal, fehlerZeigen: false) is not { } stream)
            return;

        // Ton und Sichtbarkeit stehen fest, bevor die Wiedergabe startet: Ein Tab im Hintergrund spielt nie kurz hörbar an.
        stream.IstStumm = stumm;
        using (Sammeln())
        {
            var neuerTab = new StreamTabViewModel(stream, _einstellungen.Aktuell.StandardLayout, this);
            Tabs.Add(neuerTab);
            AktiverTab ??= neuerTab;
            Aenderungen();
        }

        stream.Starten();
    }

    /// <summary>Erzeugt den Stream samt Wiedergabe und mpv-Fenster; null, wenn das scheitert (geloggt, auf Wunsch mit Dialog).</summary>
    private StreamViewModel? StreamErzeugen(Kanal kanal, bool fehlerZeigen)
    {
        StreamViewModel stream;
        try
        {
            stream = new StreamViewModel(
                kanal,
                _fabrik.Erzeugen(kanal),
                _fensterFabrik.Erzeugen(),
                this,
                _ui,
                _einstellungen.Aktuell.Lautstaerke,
                _logger);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException)
        {
            _logger.LogError(ex, "Stream von {Kanal} ließ sich nicht öffnen.", kanal.Login);
            if (fehlerZeigen)
                _dialoge.Fehler("Stream öffnen", $"Der Stream von {kanal.Anzeigename} ließ sich nicht öffnen:\n\n{ex.Message}");
            return null;
        }

        stream.Live = _liveStatus.Aktuell.GetValueOrDefault(kanal.Id);
        stream.IstAngeheftet = _vorrang.KanalId == kanal.Id;
        return stream;
    }

    /// <summary>Zieht alle Streams von <paramref name="quelle"/> als Kacheln in <paramref name="ziel"/> (Multiview).</summary>
    public void Zusammenziehen(StreamTabViewModel quelle, StreamTabViewModel ziel)
    {
        ArgumentNullException.ThrowIfNull(quelle);
        ArgumentNullException.ThrowIfNull(ziel);
        if (quelle == ziel || !Tabs.Contains(quelle) || !Tabs.Contains(ziel))
            return;

        // Ton und Chat erst am Ende nachziehen, damit nichts kurz umspringt.
        using var sammlung = Sammeln();

        // Ein neuer Multiview beginnt im eingestellten Standardlayout.
        if (!ziel.IstMultiview)
            ziel.Layout = _einstellungen.Aktuell.StandardLayout;

        // War die Quelle im Vordergrund, behält ihre ausgewählte Kachel Ton und Chat.
        var auswahl = AktiverTab == quelle ? quelle.AusgewaehlterStream : ziel.AusgewaehlterStream;
        var streams = quelle.Streams.ToList();
        if (AktiverTab == quelle)
            AktiverTab = ziel;
        Tabs.Remove(quelle);
        foreach (var stream in streams)
        {
            quelle.Entfernen(stream);
            ziel.Hinzufuegen(stream);
        }

        ziel.AusgewaehlterStream = auswahl ?? ziel.AusgewaehlterStream;
        AktiverTab = ziel;
        Aenderungen();
    }

    /// <summary>Verschiebt einen Tab an eine neue Position der Tab-Leiste.</summary>
    public void TabVerschieben(StreamTabViewModel tab, int neuerIndex)
    {
        var alt = Tabs.IndexOf(tab);
        if (alt < 0)
            return;
        neuerIndex = Math.Clamp(neuerIndex, 0, Tabs.Count - 1);
        if (alt == neuerIndex)
            return;
        Tabs.Move(alt, neuerIndex);
        Aenderungen();
    }

    /// <inheritdoc />
    public void Loesen(StreamViewModel stream)
    {
        var tab = TabVon(stream);
        if (tab is null || !tab.IstMultiview)
            return;

        using var sammlung = Sammeln();
        tab.Entfernen(stream);
        var neuerTab = new StreamTabViewModel(stream, _einstellungen.Aktuell.StandardLayout, this);
        Tabs.Insert(Tabs.IndexOf(tab) + 1, neuerTab);
        AktiverTab = neuerTab;
        Aenderungen();
    }

    /// <inheritdoc />
    public void StreamSchliessen(StreamViewModel stream)
    {
        var tab = TabVon(stream);
        if (tab is null)
            return;

        if (!tab.IstMultiview)
        {
            TabSchliessen(tab);
            return;
        }

        using var sammlung = Sammeln();
        tab.Entfernen(stream);
        Beenden(stream);
        Aenderungen();
    }

    /// <inheritdoc />
    public void TabSchliessen(StreamTabViewModel tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
            return;

        using var sammlung = Sammeln();

        // Erst den Nachbarn aktivieren, dann entfernen: Eine gebundene Tab-Leiste setzt ihre Auswahl sonst auf null,
        // sobald der ausgewählte Eintrag verschwindet.
        var warAktiv = AktiverTab == tab;
        var nachbar = Tabs.Count == 1 ? null : Tabs[index + 1 < Tabs.Count ? index + 1 : index - 1];
        if (warAktiv)
            AktiverTab = nachbar;

        var streams = tab.Streams.ToList();
        Tabs.RemoveAt(index);
        if (warAktiv && AktiverTab != nachbar)
            AktiverTab = nachbar;
        tab.IstAktiv = false;

        foreach (var stream in streams)
        {
            tab.Entfernen(stream);
            Beenden(stream);
        }

        if (Tabs.Count == 0)
            IstVollbild = false;
        Aenderungen();
    }

    /// <inheritdoc />
    void IStreamTabUmgebung.AuswahlGeaendert(StreamTabViewModel tab)
    {
        if (Tabs.Contains(tab))
            Aenderungen();
    }

    /// <inheritdoc />
    public void Auswaehlen(StreamViewModel stream)
    {
        var tab = TabVon(stream);
        if (tab is null || tab.AusgewaehlterStream == stream)
            return;
        tab.AusgewaehlterStream = stream;
        Aenderungen();
    }

    /// <inheritdoc />
    public void ZumFokus(StreamViewModel stream)
    {
        var tab = TabVon(stream);
        if (tab is null)
            return;

        using var sammlung = Sammeln();
        tab.FokusStream = stream;
        tab.AusgewaehlterStream = stream;
        Aenderungen();
    }

    /// <inheritdoc />
    public void Doppelklick(StreamViewModel stream)
    {
        var tab = TabVon(stream);
        if (tab is null)
            return;

        if (tab.IstMultiview && tab.Layout == MultiviewLayout.Fokus && tab.FokusStream != stream)
        {
            ZumFokus(stream);
            return;
        }

        Auswaehlen(stream);
        IstVollbild = !IstVollbild;
    }

    /// <inheritdoc />
    public void AnheftenUmschalten(StreamViewModel stream) => _vorrang.Umschalten(stream.Kanal.Id);

    /// <inheritdoc />
    public void KanalpunkteOeffnen(StreamViewModel stream) => Ereignisse.Ausloesen(KanalpunkteAngefordert, this, stream.Kanal, _logger);

    /// <inheritdoc />
    void IStreamUmgebung.VollbildUmschalten() => IstVollbild = !IstVollbild;

    /// <inheritdoc />
    public void WiedergabeGeaendert(StreamViewModel stream)
    {
        LiveNeustartPruefen(stream);
        Ereignisse.Ausloesen(StreamsGeaendert, this, _logger);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        // Nur der erste Aufruf (auf dem UI-Thread) löst Tabs und Streams; jeder weitere wartet nur noch.
        if (Interlocked.Exchange(ref _entsorgt, 1) == 0)
        {
            if (_gestartet)
            {
                _liveStatus.Geaendert -= BeiLiveStatusGeaendert;
                _vorrang.Geaendert -= BeiVorrangGeaendert;
                _gestartet = false;
            }

            var streams = AlleStreams.ToList();
            AktiverTab = null;
            Tabs.Clear();
            foreach (var stream in streams)
                Beenden(stream, melden: false);
        }

        Task[] offen;
        lock (_laufendeFreigaben)
            offen = [.. _laufendeFreigaben];
        await Task.WhenAll(offen);
    }

    /// <summary>Schließt den übergebenen oder, ohne Parameter, den aktiven Tab (Strg+W).</summary>
    [RelayCommand(CanExecute = nameof(HatTabs))]
    private void Schliessen(StreamTabViewModel? tab)
    {
        tab ??= AktiverTab;
        if (tab is not null)
            TabSchliessen(tab);
    }

    /// <summary>Ein Tab wurde auf einen anderen gezogen (Multiview) oder neben ihn (Reihenfolge).</summary>
    [RelayCommand]
    private void TabAblegen(Ablage? ablage)
    {
        if (ablage is not { Quelle: StreamTabViewModel quelle, Ziel: StreamTabViewModel ziel })
            return;

        if (ablage.Zone == AblageZone.Darauf)
            Zusammenziehen(quelle, ziel);
        else if (ablage.Zone != AblageZone.Keine)
            TabVerschieben(quelle, ZiehenVerhalten.ZielIndex(Tabs.IndexOf(quelle), Tabs.IndexOf(ziel), ablage.Zone));
    }

    /// <summary>Fragt nach einem beliebigen Kanal (Name oder Twitch-Adresse) und öffnet ihn (Strg+T).</summary>
    [RelayCommand]
    private void KanalOeffnen()
    {
        var kanal = _dialoge.KanalAbfragen("Kanal öffnen", "Kanalname oder Twitch-Adresse:");
        if (kanal is not null)
            Oeffnen(kanal);
    }

    [RelayCommand]
    private void NaechsterTab() => TabWechseln(+1);

    [RelayCommand]
    private void VorherigerTab() => TabWechseln(-1);

    [RelayCommand]
    private void VollbildUmschalten() => IstVollbild = !IstVollbild;

    [RelayCommand(CanExecute = nameof(IstVollbild))]
    private void VollbildBeenden() => IstVollbild = false;

    [RelayCommand(CanExecute = nameof(HatTabs))]
    private void LayoutUmschalten() => AktiverTab?.LayoutUmschaltenCommand.Execute(null);

    /// <summary>Taste M: Stream im Vordergrund stumm schalten bzw. wieder einschalten.</summary>
    [RelayCommand]
    private void StummUmschalten() => VordergrundStream?.StummUmschaltenCommand.Execute(null);

    partial void OnAktiverTabChanged(StreamTabViewModel? oldValue, StreamTabViewModel? newValue)
    {
        if (oldValue is not null)
            oldValue.IstAktiv = false;
        if (newValue is not null)
            newValue.IstAktiv = true;
        Aenderungen();
    }

    private void TabWechseln(int richtung)
    {
        if (Tabs.Count < 2)
            return;
        var index = AktiverTab is null ? 0 : Tabs.IndexOf(AktiverTab);
        AktiverTab = Tabs[(index + richtung + Tabs.Count) % Tabs.Count];
    }

    private StreamViewModel? StreamFuer(string kanalId) => AlleStreams.FirstOrDefault(s => s.Kanal.Id == kanalId);

    private StreamTabViewModel? TabVon(StreamViewModel stream) => Tabs.FirstOrDefault(t => t.Streams.Contains(stream));

    private void Beenden(StreamViewModel stream, bool melden = true)
    {
        _letzteLiveNeustarts.Remove(stream);
        _vorrang.Freigeben(stream.Kanal.Id);
        if (melden)
            Ereignisse.Ausloesen(StreamGeschlossen, this, stream.Kanal, _logger);

        var freigabe = stream.DisposeAsync().AsTask();
        lock (_laufendeFreigaben)
            _laufendeFreigaben.Add(freigabe);
        freigabe.ContinueWith(
            t =>
            {
                lock (_laufendeFreigaben)
                    _laufendeFreigaben.Remove(t);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        freigabe.OhneWarten(_logger, $"Stream von {stream.Kanal.Login} beenden");
    }

    /// <summary>Fasst die Änderungen eines zusammengesetzten Vorgangs zusammen; nachgezogen wird einmal am Ende.</summary>
    private Sammlung Sammeln()
    {
        _sammelTiefe++;
        return new Sammlung(this);
    }

    private void SammelnBeenden()
    {
        if (--_sammelTiefe == 0 && _aenderungenAusstehend)
        {
            _aenderungenAusstehend = false;
            Aenderungen();
        }
    }

    /// <summary>Ton, Sichtbarkeit, Multiview-Ziele und Ereignisse nach jeder Änderung an Tabs oder Auswahl nachziehen.</summary>
    private void Aenderungen()
    {
        if (_sammelTiefe > 0)
        {
            _aenderungenAusstehend = true;
            return;
        }

        foreach (var tab in Tabs)
        {
            var istVordergrund = tab == AktiverTab;
            foreach (var stream in tab.Streams)
            {
                stream.IstHoerbar = istVordergrund && stream == tab.AusgewaehlterStream;
                stream.IstSichtbar = istVordergrund;
            }

            var quelle = tab;
            tab.MultiviewZiele = Tabs
                .Where(z => z != quelle)
                .Select(z => new MultiviewZiel(z.Titel, new RelayCommand(() => Zusammenziehen(quelle, z))))
                .ToArray();
        }

        OnPropertyChanged(nameof(HatTabs));
        SchliessenCommand.NotifyCanExecuteChanged();
        LayoutUmschaltenCommand.NotifyCanExecuteChanged();

        var vordergrund = VordergrundStream;
        if (vordergrund != _letzterVordergrund)
        {
            _letzterVordergrund = vordergrund;
            OnPropertyChanged(nameof(VordergrundStream));
            Ereignisse.Ausloesen(VordergrundGeaendert, this, _logger);
        }

        Ereignisse.Ausloesen(StreamsGeaendert, this, _logger);
    }

    private void BeiLiveStatusGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(() =>
    {
        if (!_gestartet)
            return;

        var aktuell = _liveStatus.Aktuell;
        foreach (var stream in AlleStreams.ToList())
        {
            stream.Live = aktuell.GetValueOrDefault(stream.Kanal.Id);
            LiveNeustartPruefen(stream);
        }
    });

    /// <summary>
    /// Die Wiedergabe versucht es bei „offline“ nicht selbst erneut. Führt Twitch den Kanal als live, startet sie hier
    /// neu: beim Live-Gehen ebenso wie nach einem kurzen Abriss, den Streamlink als „offline“ meldet, während der Kanal
    /// durchgehend live ist. Höchstens einmal je <see cref="LiveNeustartAbstand"/> und Stream.
    /// </summary>
    private void LiveNeustartPruefen(StreamViewModel stream)
    {
        if (stream.Zustand != WiedergabeZustand.Offline || stream.Live?.IstLive != true)
            return;

        var jetzt = _zeit.GetUtcNow();
        if (_letzteLiveNeustarts.TryGetValue(stream, out var letzter) && jetzt - letzter < LiveNeustartAbstand)
            return;

        _letzteLiveNeustarts[stream] = jetzt;
        stream.NeuStartenWeilLive();
    }

    private void BeiVorrangGeaendert(object? sender, EventArgs e)
    {
        foreach (var stream in AlleStreams)
            stream.IstAngeheftet = _vorrang.KanalId == stream.Kanal.Id;
        Ereignisse.Ausloesen(StreamsGeaendert, this, _logger);
    }

    /// <summary>Beendet beim Freigeben eine Sammlung von Änderungen (siehe <see cref="Sammeln"/>).</summary>
    private readonly struct Sammlung(StreamBereichViewModel bereich) : IDisposable
    {
        public void Dispose() => bereich.SammelnBeenden();
    }
}
