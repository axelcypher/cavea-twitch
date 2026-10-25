using System.Collections.ObjectModel;
using Cavea.App.Infrastruktur;
using Cavea.App.Streams;
using Cavea.Core.Kanaele;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cavea.App.Kanaele;

/// <summary>Ein live laufender Kanal der Kanalliste in der Seitenleiste.</summary>
public sealed partial class LiveKanalViewModel : ObservableObject
{
    /// <summary>Erzeugt den Anzeigeeintrag eines Live-Kanals.</summary>
    public LiveKanalViewModel(Kanal kanal) => Kanal = kanal;

    /// <summary>Zugeordneter Twitch-Kanal.</summary>
    public Kanal Kanal { get; }

    /// <summary>Anzeigename des Kanals.</summary>
    public string Name => Kanal.Anzeigename;

    /// <summary>Anfangsbuchstabe für die eingeklappte Seitenleiste.</summary>
    public string Kuerzel => string.IsNullOrEmpty(Kanal.Anzeigename) ? "?" : Kanal.Anzeigename[..1].ToUpper(Anzeige.Kultur);

    /// <summary>Titel für die Anzeige.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Beschreibung))]
    public partial string? Titel { get; set; }

    /// <summary>Aktuelle Kategorie des Live-Kanals.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Beschreibung))]
    public partial string? Kategorie { get; set; }

    /// <summary>Aktuelle Zuschauerzahl des Live-Kanals.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZuschauerText), nameof(Beschreibung))]
    public partial int Zuschauer { get; set; }

    /// <summary>Angezeigte Laufzeit des Streams.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Beschreibung))]
    public partial string? Laufzeit { get; set; }

    /// <summary>Formatierte Zuschauerzahl für die Anzeige.</summary>
    public string ZuschauerText => Anzeige.Zahl(Zuschauer);

    /// <summary>Tooltip und Screenreader-Text.</summary>
    public string Beschreibung =>
        string.Join("\n", new[]
        {
            Name,
            Titel,
            string.Join(" · ", new[] { Kategorie, $"{ZuschauerText} Zuschauer", Laufzeit is null ? null : $"live seit {Laufzeit} h" }.Where(t => !string.IsNullOrWhiteSpace(t))),
        }.Where(t => !string.IsNullOrWhiteSpace(t)));

    internal void Uebernehmen(LiveStatus status, DateTimeOffset jetzt)
    {
        Titel = status.Titel;
        Kategorie = status.Kategorie;
        Zuschauer = status.Zuschauer;
        Laufzeit = status.LiveSeit is { } seit ? Anzeige.Laufzeit(jetzt - seit) : null;
    }
}

/// <summary>
/// Seitenleiste: zeigt nur die gerade live laufenden Kanäle der Kanalliste, in Rangfolge, einklappbar.
/// Ein Klick öffnet den Stream bzw. aktiviert seinen Tab.
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden.</remarks>
public sealed partial class SeitenleisteViewModel : ObservableObject, IDisposable
{
    private readonly IKanalliste _kanalliste;
    private readonly ILiveStatusDienst _liveStatus;
    private readonly IKanalOeffner _oeffner;
    private readonly IDialogDienst _dialoge;
    private readonly IUiThread _ui;
    private readonly TimeProvider _zeit;
    private bool _gestartet;

    /// <summary>Verbindet die Kanalliste mit Live-Status und Kanalaktionen.</summary>
    public SeitenleisteViewModel(IKanalliste kanalliste, ILiveStatusDienst liveStatus, IKanalOeffner oeffner, IDialogDienst dialoge, IUiThread ui, TimeProvider zeit)
    {
        _kanalliste = kanalliste;
        _liveStatus = liveStatus;
        _oeffner = oeffner;
        _dialoge = dialoge;
        _ui = ui;
        _zeit = zeit;
    }

    /// <summary>Live laufende Kanäle der Kanalliste in Rangfolge.</summary>
    public ObservableCollection<LiveKanalViewModel> LiveKanaele { get; } = [];

    /// <summary>Gibt an, ob die Seitenleiste eingeklappt ist.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EinklappenBeschriftung))]
    public partial bool IstEingeklappt { get; set; }

    /// <summary>Gibt an, ob die Kanalliste keine Einträge enthält.</summary>
    [ObservableProperty]
    public partial bool IstKanallisteLeer { get; private set; } = true;

    /// <summary>Beschriftung zum Ein- oder Ausklappen der Seitenleiste.</summary>
    public string EinklappenBeschriftung => IstEingeklappt ? "Seitenleiste ausklappen" : "Seitenleiste einklappen";

    /// <summary>Überschrift mit der Anzahl der Live-Kanäle.</summary>
    public string Ueberschrift => $"Live ({LiveKanaele.Count})";

    /// <summary>Hinweis, wenn nichts live ist; null, wenn Kanäle angezeigt werden.</summary>
    public string? LeerText => LiveKanaele.Count > 0
        ? null
        : IstKanallisteLeer ? "Deine Kanalliste ist leer." : "Gerade ist keiner deiner Kanäle live.";

    /// <summary>Meldet die Ereignisse an und baut die Liste auf.</summary>
    public void Starten()
    {
        if (_gestartet)
            return;
        _gestartet = true;
        _kanalliste.Geaendert += BeiAenderung;
        _liveStatus.Geaendert += BeiAenderung;
        Abgleichen();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_gestartet)
            return;
        _gestartet = false;
        _kanalliste.Geaendert -= BeiAenderung;
        _liveStatus.Geaendert -= BeiAenderung;
    }

    /// <summary>Bringt die Liste in die Reihenfolge der Kanalliste, ohne vorhandene Einträge neu zu erzeugen.</summary>
    internal void Abgleichen()
    {
        var aktuell = _liveStatus.Aktuell;
        var jetzt = _zeit.GetUtcNow();
        var eintraege = _kanalliste.Eintraege;
        var soll = eintraege
            .Where(k => aktuell.TryGetValue(k.Id, out var s) && s.IstLive)
            .DistinctBy(k => k.Id)
            .ToList();

        for (var i = 0; i < soll.Count; i++)
        {
            var kanal = soll[i];
            var vorhanden = -1;
            for (var j = i; j < LiveKanaele.Count; j++)
            {
                if (LiveKanaele[j].Kanal.Id == kanal.Id)
                {
                    vorhanden = j;
                    break;
                }
            }

            LiveKanalViewModel eintrag;
            if (vorhanden < 0)
            {
                eintrag = new LiveKanalViewModel(kanal);
                LiveKanaele.Insert(i, eintrag);
            }
            else
            {
                if (vorhanden != i)
                    LiveKanaele.Move(vorhanden, i);
                eintrag = LiveKanaele[i];
            }

            eintrag.Uebernehmen(aktuell[kanal.Id], jetzt);
        }

        while (LiveKanaele.Count > soll.Count)
            LiveKanaele.RemoveAt(LiveKanaele.Count - 1);

        IstKanallisteLeer = eintraege.Count == 0;
        OnPropertyChanged(nameof(Ueberschrift));
        OnPropertyChanged(nameof(LeerText));
    }

    [RelayCommand]
    private void Oeffnen(LiveKanalViewModel? kanal)
    {
        if (kanal is not null)
            _oeffner.Oeffnen(kanal.Kanal);
    }

    [RelayCommand]
    private void EinklappenUmschalten() => IstEingeklappt = !IstEingeklappt;

    [RelayCommand]
    private void Verwalten() => _dialoge.KanallisteVerwaltenZeigen();

    private void BeiAenderung(object? sender, EventArgs e) => _ui.Ausfuehren(() =>
    {
        if (_gestartet)
            Abgleichen();
    });
}
