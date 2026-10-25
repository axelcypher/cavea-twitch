using System.Collections.ObjectModel;
using System.Windows.Input;
using Cavea.Core.Einstellungen;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cavea.App.Streams;

/// <summary>Was ein Stream-Tab von seinem Stream-Bereich braucht.</summary>
public interface IStreamTabUmgebung
{
    /// <summary>Schließt den Stream-Tab mit seinen Kacheln.</summary>
    void TabSchliessen(StreamTabViewModel tab);

    /// <summary>Ausgewählte Kachel oder Fokus hat gewechselt; Ton und Chat müssen folgen.</summary>
    void AuswahlGeaendert(StreamTabViewModel tab);
}

/// <summary>Ziel im Kontextmenü „Zu Multiview hinzufügen …“.</summary>
/// <param name="Titel">Titel des Ziel-Tabs.</param>
/// <param name="Befehl">Zieht den Tab mit dem Kontextmenü auf dieses Ziel.</param>
public sealed record MultiviewZiel(string Titel, ICommand Befehl);

/// <summary>
/// Ein Stream-Tab: ein einzelner Stream oder ein Multiview aus mehreren Kacheln. Ein Stream ist entweder
/// eigener Tab oder Kachel, nie beides.
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden.</remarks>
public sealed partial class StreamTabViewModel : ObservableObject
{
    private readonly IStreamTabUmgebung _umgebung;

    /// <summary>Erzeugt einen Stream-Tab mit der ersten Kachel.</summary>
    public StreamTabViewModel(StreamViewModel erster, MultiviewLayout layout, IStreamTabUmgebung umgebung)
    {
        ArgumentNullException.ThrowIfNull(erster);
        _umgebung = umgebung;
        Layout = layout;
        Hinzufuegen(erster);
    }

    /// <summary>Streams des Tabs; mehr als einer bedeutet Multiview.</summary>
    public ObservableCollection<StreamViewModel> Streams { get; } = [];

    /// <summary>Ausgewählte Kachel: hat Ton, ihr Chat steht im Chat-Bereich. Bei einem einzelnen Stream dieser.</summary>
    [ObservableProperty]
    public partial StreamViewModel? AusgewaehlterStream { get; set; }

    /// <summary>Große Kachel im Fokus-Layout.</summary>
    [ObservableProperty]
    public partial StreamViewModel? FokusStream { get; set; }

    /// <summary>Anordnung der Kacheln im Multiview.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LayoutBeschriftung))]
    public partial MultiviewLayout Layout { get; set; }

    /// <summary>Gibt an, ob der Tab aktiv ist.</summary>
    [ObservableProperty]
    public partial bool IstAktiv { get; set; }

    /// <summary>Andere Tabs, auf die sich dieser Tab ziehen lässt.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HatMultiviewZiele))]
    public partial IReadOnlyList<MultiviewZiel> MultiviewZiele { get; set; } = [];

    /// <summary>Gibt an, ob Ziele zum Verschieben in ein Multiview verfügbar sind.</summary>
    public bool HatMultiviewZiele => MultiviewZiele.Count > 0;

    /// <summary>Gibt an, ob der Stream-Tab mehrere Kacheln enthält.</summary>
    public bool IstMultiview => Streams.Count > 1;

    /// <summary>Titel für die Anzeige.</summary>
    public string Titel => IstMultiview ? $"Multiview ({Streams.Count})" : Streams.FirstOrDefault()?.Titel ?? string.Empty;

    /// <summary>Alle Kanäle des Tabs, z. B. für den Tooltip.</summary>
    public string Beschreibung => string.Join(", ", Streams.Select(s => s.Titel));

    /// <summary>Beschriftung zum Wechseln der Multiview-Anordnung.</summary>
    public string LayoutBeschriftung => Layout == MultiviewLayout.Fokus ? "Zum Raster-Layout wechseln" : "Zum Fokus-Layout wechseln";

    internal void Hinzufuegen(StreamViewModel stream)
    {
        Streams.Add(stream);
        AusgewaehlterStream ??= stream;
        FokusStream ??= stream;
        Aktualisieren();
    }

    internal void Entfernen(StreamViewModel stream)
    {
        var index = Streams.IndexOf(stream);
        if (index < 0)
            return;

        Streams.RemoveAt(index);
        stream.IstAusgewaehlt = false;
        stream.IstFokus = false;
        stream.IstImMultiview = false;

        if (AusgewaehlterStream == stream)
            AusgewaehlterStream = Streams.Count == 0 ? null : Streams[Math.Min(index, Streams.Count - 1)];
        if (FokusStream == stream)
            FokusStream = AusgewaehlterStream;
        Aktualisieren();
    }

    partial void OnAusgewaehlterStreamChanged(StreamViewModel? value)
    {
        Aktualisieren();
        _umgebung.AuswahlGeaendert(this);
    }

    partial void OnFokusStreamChanged(StreamViewModel? value) => Aktualisieren();

    [RelayCommand]
    private void LayoutUmschalten() =>
        Layout = Layout == MultiviewLayout.Fokus ? MultiviewLayout.Raster : MultiviewLayout.Fokus;

    [RelayCommand]
    private void Schliessen() => _umgebung.TabSchliessen(this);

    private void Aktualisieren()
    {
        var multiview = IstMultiview;
        foreach (var stream in Streams)
        {
            stream.IstImMultiview = multiview;
            stream.IstAusgewaehlt = stream == AusgewaehlterStream;
            stream.IstFokus = stream == FokusStream;
        }

        OnPropertyChanged(nameof(IstMultiview));
        OnPropertyChanged(nameof(Titel));
        OnPropertyChanged(nameof(Beschreibung));
    }
}
