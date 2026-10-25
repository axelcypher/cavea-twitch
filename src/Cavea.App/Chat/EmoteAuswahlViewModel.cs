using System.Collections.ObjectModel;
using Cavea.App.Bilder;
using Cavea.Core.Emotes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cavea.App.Chat;

/// <summary>Emote-Auswahl als Popup: nach Quelle gruppiert, mit Suche, virtualisiert in Reihen.</summary>
public sealed partial class EmoteAuswahlViewModel : ObservableObject
{
    /// <summary>Emotes je Reihe; die Liste virtualisiert ganze Reihen.</summary>
    public const int ProReihe = 8;

    private static readonly EmoteQuelle[] Reihenfolge = [EmoteQuelle.Twitch, EmoteQuelle.SiebenTv, EmoteQuelle.Bttv, EmoteQuelle.Ffz];

    private readonly Func<IReadOnlyCollection<Emote>> _quelle;
    private readonly IBildCache _bilder;
    private readonly Action<Emote> _einfuegen;
    private IReadOnlyList<Emote> _alle = [];

    /// <param name="quelle">Liefert die im Kanal nutzbaren Emotes.</param>
    /// <param name="bilder">Bildcache; Bilder werden erst für sichtbare Reihen angefordert.</param>
    /// <param name="einfuegen">Fügt das gewählte Emote in die Eingabe ein.</param>
    public EmoteAuswahlViewModel(Func<IReadOnlyCollection<Emote>> quelle, IBildCache bilder, Action<Emote> einfuegen)
    {
        _quelle = quelle;
        _bilder = bilder;
        _einfuegen = einfuegen;
    }

    /// <summary>Gruppenköpfe und Emote-Reihen in Anzeigereihenfolge.</summary>
    public ObservableCollection<EmoteAuswahlZeile> Zeilen { get; } = [];

    /// <summary>Suchtext zum Filtern der Emote-Auswahl.</summary>
    [ObservableProperty]
    public partial string Suche { get; set; } = string.Empty;

    /// <summary>Gibt an, ob die Emote-Auswahl geöffnet ist.</summary>
    [ObservableProperty]
    public partial bool IstOffen { get; set; }

    /// <summary>Gibt an, ob die Emote-Auswahl keine Treffer enthält.</summary>
    [ObservableProperty]
    public partial bool IstLeer { get; set; } = true;

    /// <summary>Holt die aktuellen Emotes des Kanals und baut die Liste neu auf.</summary>
    public void Laden()
    {
        _alle = [.. _quelle()];
        Aufbauen();
    }

    partial void OnSucheChanged(string value) => Aufbauen();

    partial void OnIstOffenChanged(bool value)
    {
        if (value)
        {
            Suche = string.Empty;
            Laden();
        }
    }

    [RelayCommand]
    private void Auswaehlen(EmoteAuswahlEintrag? eintrag)
    {
        if (eintrag is not null)
            _einfuegen(eintrag.Emote);
    }

    [RelayCommand]
    private void Schliessen() => IstOffen = false;

    private void Aufbauen()
    {
        var suche = Suche.Trim();
        var treffer = _alle
            .Where(e => suche.Length == 0 || e.Name.Contains(suche, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(e => (e.Quelle, e.Name))
            .ToLookup(e => e.Quelle);

        Zeilen.Clear();
        foreach (var quelle in Reihenfolge)
        {
            var gruppe = treffer[quelle].OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (gruppe.Count == 0)
                continue;

            Zeilen.Add(new EmoteGruppenKopf(ChatZeilenFabrik.QuellenName(quelle), gruppe.Count));
            foreach (var reihe in gruppe.Chunk(ProReihe))
                Zeilen.Add(new EmoteReihe([.. reihe.Select(e => new EmoteAuswahlEintrag(e, _bilder))]));
        }

        IstLeer = Zeilen.Count == 0;
    }
}

/// <summary>Zeile der Emote-Auswahl.</summary>
public abstract record EmoteAuswahlZeile
{
    /// <summary>Vorlesbarer Text der Zeile.</summary>
    public abstract string Beschreibung { get; }
}

/// <summary>Überschrift einer Quelle, z. B. „7TV (120)“.</summary>
public sealed record EmoteGruppenKopf(string Quelle, int Anzahl) : EmoteAuswahlZeile
{
    /// <summary>Titel für die Anzeige.</summary>
    public string Titel => $"{Quelle} ({Anzahl})";

    public override string Beschreibung => $"{Quelle}-Emotes, {Anzahl}";
}

/// <summary>Bis zu <see cref="EmoteAuswahlViewModel.ProReihe"/> Emotes nebeneinander.</summary>
public sealed record EmoteReihe(IReadOnlyList<EmoteAuswahlEintrag> Eintraege) : EmoteAuswahlZeile
{
    public override string Beschreibung => string.Join(", ", Eintraege.Select(e => e.Emote.Name));
}

/// <summary>Ein wählbares Emote; das Bild wird erst angefordert, wenn die Reihe sichtbar wird.</summary>
public sealed class EmoteAuswahlEintrag
{
    private readonly IBildCache _bilder;
    private BildEintrag? _bild;

    /// <summary>Verbindet ein Emote mit dem Bildspeicher.</summary>
    public EmoteAuswahlEintrag(Emote emote, IBildCache bilder)
    {
        Emote = emote;
        _bilder = bilder;
    }

    /// <summary>Emote des Auswahleintrags.</summary>
    public Emote Emote { get; }

    /// <summary>Bildeintrag des Emotes.</summary>
    public BildEintrag Bild => _bild ??= _bilder.Holen(Emote.Bild2x);

    /// <summary>Beschreibender Text für die Anzeige.</summary>
    public string Beschreibung => $"{Emote.Name} ({ChatZeilenFabrik.QuellenName(Emote.Quelle)})";
}
