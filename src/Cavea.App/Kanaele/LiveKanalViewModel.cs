using Cavea.App.Bilder;
using Cavea.App.Infrastruktur;
using Cavea.Core.Kanaele;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cavea.App.Kanaele;

/// <summary>
/// Ein Kanal der Kanalliste in der Seitenleiste: angemeldet nur live laufende Kanäle mit Titel und Zuschauern,
/// abgemeldet alle Kanäle ohne Live-Angaben.
/// </summary>
public sealed partial class LiveKanalViewModel : ObservableObject
{
    /// <summary>Erzeugt den Anzeigeeintrag eines Kanals.</summary>
    public LiveKanalViewModel(Kanal kanal) => Kanal = kanal;

    /// <summary>Zugeordneter Twitch-Kanal.</summary>
    public Kanal Kanal { get; }

    /// <summary>Anzeigename des Kanals.</summary>
    public string Name => Kanal.Anzeigename;

    /// <summary>Anfangsbuchstabe, solange kein Kanalbild da ist (lädt noch, Fehler, ohne Anmeldung).</summary>
    public string Kuerzel => string.IsNullOrEmpty(Kanal.Anzeigename) ? "?" : Kanal.Anzeigename[..1].ToUpper(Anzeige.Kultur);

    /// <summary>Kanalbild (Twitch-Profilbild) aus dem Bildcache; null, solange die Adresse nicht bekannt ist.</summary>
    [ObservableProperty]
    public partial BildEintrag? Bild { get; internal set; }

    /// <summary>Ob der Stream dieses Kanals im Vordergrund läuft (Tab bzw. ausgewählte Kachel).</summary>
    [ObservableProperty]
    public partial bool IstGewaehlt { get; internal set; }

    /// <summary>Ob der Kanal laut Live-Status gerade sendet; ohne Anmeldung unbekannt und damit false.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Beschreibung))]
    public partial bool IstLive { get; private set; }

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
    public string Beschreibung => !IstLive
        ? $"{Name} (Live-Status unbekannt)"
        : string.Join("\n", new[]
        {
            Name,
            Titel,
            string.Join(" · ", new[] { Kategorie, $"{ZuschauerText} Zuschauer", Laufzeit is null ? null : $"live seit {Laufzeit} h" }.Where(t => !string.IsNullOrWhiteSpace(t))),
        }.Where(t => !string.IsNullOrWhiteSpace(t)));

    /// <summary>Übernimmt den Live-Status; null heißt unbekannt (abgemeldet).</summary>
    internal void Uebernehmen(LiveStatus? status, DateTimeOffset jetzt)
    {
        IstLive = status?.IstLive == true;
        Titel = status?.Titel;
        Kategorie = status?.Kategorie;
        Zuschauer = status?.Zuschauer ?? 0;
        Laufzeit = status?.LiveSeit is { } seit ? Anzeige.Laufzeit(jetzt - seit) : null;
    }
}
