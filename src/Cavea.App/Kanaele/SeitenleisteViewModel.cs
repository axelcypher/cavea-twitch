using System.Collections.ObjectModel;
using Cavea.App.Anmeldung;
using Cavea.App.Bilder;
using Cavea.App.Infrastruktur;
using Cavea.App.Streams;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Kanaele;

/// <summary>
/// Seitenleiste: zeigt die gerade live laufenden Kanäle der Kanalliste in Rangfolge, einklappbar. Ohne
/// API-Anmeldung gibt es keinen Live-Status; dann stehen alle Kanäle der Liste darin, damit die Wiedergabe trotzdem
/// mit einem Klick startet. Ein Klick öffnet den Stream bzw. aktiviert seinen Tab; der Kanal im Vordergrund ist markiert.
/// Kanalbilder kommen aus <see cref="IProfilbilder"/> (angemeldet für alle Kanäle der Kanalliste, nur fehlende) und
/// werden über den <see cref="IBildCache"/> geladen; bis dahin zeigt die Ansicht den Anfangsbuchstaben.
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden. Der eingeklappte Zustand wird in den Einstellungen gespeichert.</remarks>
public sealed partial class SeitenleisteViewModel : ObservableObject, IDisposable
{
    private readonly IKanalliste _kanalliste;
    private readonly ILiveStatusDienst _liveStatus;
    private readonly IKanalOeffner _oeffner;
    private readonly IDialogDienst _dialoge;
    private readonly ITwitchAnmeldung _anmeldung;
    private readonly IApiAnmeldung _apiAnmeldung;
    private readonly IProfilbilder _profilbilder;
    private readonly IBildCache _bilder;
    private readonly IEinstellungen _einstellungen;
    private readonly IUiThread _ui;
    private readonly TimeProvider _zeit;
    private readonly ILogger<SeitenleisteViewModel> _logger;
    private bool _gestartet;

    /// <summary>Verbindet die Kanalliste mit Live-Status, Anmeldung, Kanalbildern und Kanalaktionen.</summary>
    public SeitenleisteViewModel(
        IKanalliste kanalliste,
        ILiveStatusDienst liveStatus,
        IKanalOeffner oeffner,
        IDialogDienst dialoge,
        ITwitchAnmeldung anmeldung,
        IApiAnmeldung apiAnmeldung,
        IProfilbilder profilbilder,
        IBildCache bilder,
        IEinstellungen einstellungen,
        IUiThread ui,
        TimeProvider zeit,
        ILogger<SeitenleisteViewModel> logger)
    {
        _kanalliste = kanalliste;
        _liveStatus = liveStatus;
        _oeffner = oeffner;
        _dialoge = dialoge;
        _anmeldung = anmeldung;
        _apiAnmeldung = apiAnmeldung;
        _profilbilder = profilbilder;
        _bilder = bilder;
        _einstellungen = einstellungen;
        _ui = ui;
        _zeit = zeit;
        _logger = logger;
    }

    /// <summary>Angezeigte Kanäle in Rangfolge: angemeldet die live laufenden, abgemeldet alle.</summary>
    public ObservableCollection<LiveKanalViewModel> AngezeigteKanaele { get; } = [];

    /// <summary>Gibt an, ob die Seitenleiste eingeklappt ist.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EinklappenBeschriftung))]
    public partial bool IstEingeklappt { get; set; }

    /// <summary>Gibt an, ob die Kanalliste keine Einträge enthält.</summary>
    [ObservableProperty]
    public partial bool IstKanallisteLeer { get; private set; } = true;

    /// <summary>Ob eine API-Anmeldung besteht und damit ein Live-Status vorliegt.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hinweis))]
    public partial bool IstAngemeldet { get; private set; }

    /// <summary>Beschriftung zum Ein- oder Ausklappen der Seitenleiste.</summary>
    public string EinklappenBeschriftung => IstEingeklappt ? "Seitenleiste ausklappen" : "Seitenleiste einklappen";

    /// <summary>Abschnittskopf mit der Anzahl der angezeigten Kanäle, in Großbuchstaben wie alle Abschnittsköpfe.</summary>
    public string Ueberschrift => IstAngemeldet ? $"LIVE · {AngezeigteKanaele.Count}" : $"KANÄLE · {AngezeigteKanaele.Count}";

    /// <summary>Hinweis, wenn nichts angezeigt wird; null, wenn Kanäle angezeigt werden.</summary>
    public string? LeerText => AngezeigteKanaele.Count > 0
        ? null
        : IstKanallisteLeer ? "Deine Kanalliste ist leer." : "Gerade ist keiner deiner Kanäle live.";

    /// <summary>Erklärung im abgemeldeten Zustand, sonst null.</summary>
    public string? Hinweis => IstAngemeldet ? null : "Ohne Twitch-Anmeldung gibt es keinen Live-Status.";

    /// <summary>Meldet die Ereignisse an und baut die Liste auf.</summary>
    public void Starten()
    {
        if (_gestartet)
            return;

        IstEingeklappt = _einstellungen.Aktuell.SeitenleisteEingeklappt;
        _gestartet = true;
        _kanalliste.Geaendert += BeiAenderung;
        _liveStatus.Geaendert += BeiAenderung;
        _anmeldung.ZugangGeaendert += BeiAenderung;
        _profilbilder.Geaendert += BeiNeuenBildern;
        _oeffner.VordergrundGeaendert += BeiVordergrundGeaendert;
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
        _anmeldung.ZugangGeaendert -= BeiAenderung;
        _profilbilder.Geaendert -= BeiNeuenBildern;
        _oeffner.VordergrundGeaendert -= BeiVordergrundGeaendert;
    }

    /// <summary>Bringt die Liste in die Reihenfolge der Kanalliste, ohne vorhandene Einträge neu zu erzeugen.</summary>
    internal void Abgleichen()
    {
        IstAngemeldet = _anmeldung.Zustand == AnmeldeZustand.Angemeldet;
        var aktuell = IstAngemeldet ? _liveStatus.Aktuell : new Dictionary<string, LiveStatus>();
        var jetzt = _zeit.GetUtcNow();
        var eintraege = _kanalliste.Eintraege;
        var soll = eintraege
            .Where(k => !IstAngemeldet || (aktuell.TryGetValue(k.Id, out var s) && s.IstLive))
            .DistinctBy(k => k.Id)
            .ToList();

        for (var i = 0; i < soll.Count; i++)
        {
            var kanal = soll[i];
            var vorhanden = -1;
            for (var j = i; j < AngezeigteKanaele.Count; j++)
            {
                if (AngezeigteKanaele[j].Kanal.Id == kanal.Id)
                {
                    vorhanden = j;
                    break;
                }
            }

            LiveKanalViewModel eintrag;
            if (vorhanden < 0)
            {
                eintrag = new LiveKanalViewModel(kanal);
                AngezeigteKanaele.Insert(i, eintrag);
            }
            else
            {
                if (vorhanden != i)
                    AngezeigteKanaele.Move(vorhanden, i);
                eintrag = AngezeigteKanaele[i];
            }

            eintrag.Uebernehmen(aktuell.GetValueOrDefault(kanal.Id), jetzt);
        }

        while (AngezeigteKanaele.Count > soll.Count)
            AngezeigteKanaele.RemoveAt(AngezeigteKanaele.Count - 1);

        IstKanallisteLeer = eintraege.Count == 0;
        OnPropertyChanged(nameof(Ueberschrift));
        OnPropertyChanged(nameof(LeerText));

        BilderZuordnen();
        AuswahlAbgleichen();

        // Alle Kanäle der Liste auf einmal, damit ein Kanal sein Bild schon hat, wenn er live geht.
        _profilbilder.Anfordern(eintraege.Select(k => k.Id));
    }

    /// <summary>Gibt jedem Eintrag sein Kanalbild, sobald dessen Adresse bekannt ist.</summary>
    private void BilderZuordnen()
    {
        foreach (var eintrag in AngezeigteKanaele)
        {
            if (_profilbilder.Adresse(eintrag.Kanal.Id) is { } adresse && eintrag.Bild?.Adresse != adresse)
                eintrag.Bild = _bilder.Holen(adresse);
        }
    }

    /// <summary>Markiert den Kanal, dessen Stream im Vordergrund läuft.</summary>
    private void AuswahlAbgleichen()
    {
        var vordergrund = _oeffner.VordergrundKanal?.Id;
        foreach (var eintrag in AngezeigteKanaele)
            eintrag.IstGewaehlt = eintrag.Kanal.Id == vordergrund;
    }

    partial void OnIstEingeklapptChanged(bool value)
    {
        if (_gestartet)
            EingeklapptSpeichernAsync(value).OhneWarten(_logger, "Seitenleiste merken");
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

    [RelayCommand]
    private async Task AnmeldenAsync() => await _apiAnmeldung.AnmeldenAsync();

    private async Task EingeklapptSpeichernAsync(bool eingeklappt)
    {
        try
        {
            await _einstellungen.AendernAsync(e => e with { SeitenleisteEingeklappt = eingeklappt }, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nur eine Bequemlichkeit; beim nächsten Umschalten wird es erneut versucht.
            _logger.LogWarning(ex, "Zustand der Seitenleiste ließ sich nicht speichern.");
        }
    }

    private void BeiAenderung(object? sender, EventArgs e) => _ui.Ausfuehren(() =>
    {
        if (_gestartet)
            Abgleichen();
    });

    private void BeiNeuenBildern(object? sender, EventArgs e) => _ui.Ausfuehren(() =>
    {
        if (_gestartet)
            BilderZuordnen();
    });

    private void BeiVordergrundGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(() =>
    {
        if (_gestartet)
            AuswahlAbgleichen();
    });
}
