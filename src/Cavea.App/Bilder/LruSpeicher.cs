namespace Cavea.App.Bilder;

/// <summary>
/// Speicher mit Verdrängung des am längsten nicht genutzten Eintrags, begrenzt nach Anzahl und Kosten.
/// Nicht threadsicher; Aufrufer sperren selbst.
/// </summary>
public sealed class LruSpeicher<TSchluessel, TWert>
    where TSchluessel : notnull
{
    private readonly Dictionary<TSchluessel, LinkedListNode<Eintrag>> _index = [];
    private readonly LinkedList<Eintrag> _reihenfolge = new();
    private readonly Func<TWert, long> _kosten;

    /// <param name="maxEintraege">Höchstzahl der Einträge.</param>
    /// <param name="maxKosten">Höchstsumme der Kosten aller Einträge.</param>
    /// <param name="kosten">Kosten eines Eintrags; ändern sie sich, <see cref="KostenAktualisieren"/> aufrufen.</param>
    public LruSpeicher(int maxEintraege, long maxKosten, Func<TWert, long> kosten)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEintraege);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxKosten);
        ArgumentNullException.ThrowIfNull(kosten);
        MaxEintraege = maxEintraege;
        MaxKosten = maxKosten;
        _kosten = kosten;
    }

    /// <summary>Maximale Anzahl gespeicherter Einträge.</summary>
    public int MaxEintraege { get; }

    /// <summary>Maximale Gesamtkosten der gespeicherten Einträge.</summary>
    public long MaxKosten { get; }

    /// <summary>Aktuelle Anzahl gespeicherter Einträge.</summary>
    public int Anzahl => _index.Count;

    /// <summary>Summe der zuletzt ermittelten Kosten aller Einträge.</summary>
    public long Kosten { get; private set; }

    /// <summary>Sucht einen Eintrag und markiert ihn als zuletzt genutzt.</summary>
    public bool TryGet(TSchluessel schluessel, out TWert wert)
    {
        if (_index.TryGetValue(schluessel, out var knoten))
        {
            _reihenfolge.Remove(knoten);
            _reihenfolge.AddFirst(knoten);
            wert = knoten.Value.Wert;
            return true;
        }

        wert = default!;
        return false;
    }

    /// <summary>Fügt einen Eintrag hinzu oder ersetzt ihn und verdrängt bei Bedarf alte Einträge.</summary>
    public void Setzen(TSchluessel schluessel, TWert wert)
    {
        if (_index.Remove(schluessel, out var alt))
        {
            _reihenfolge.Remove(alt);
            Kosten -= alt.Value.Kosten;
        }

        var eintrag = new Eintrag(schluessel, wert, _kosten(wert));
        _index[schluessel] = _reihenfolge.AddFirst(eintrag);
        Kosten += eintrag.Kosten;
        Verdraengen();
    }

    /// <summary>Ermittelt die Kosten eines Eintrags neu, etwa wenn ein Bild fertig geladen ist, und verdrängt bei Bedarf.</summary>
    public void KostenAktualisieren(TSchluessel schluessel)
    {
        if (!_index.TryGetValue(schluessel, out var knoten))
            return;

        var neu = _kosten(knoten.Value.Wert);
        Kosten += neu - knoten.Value.Kosten;
        knoten.Value.Kosten = neu;
        Verdraengen();
    }

    /// <summary>Ob der Schlüssel enthalten ist, ohne die Nutzungsreihenfolge zu ändern.</summary>
    public bool Enthaelt(TSchluessel schluessel) => _index.ContainsKey(schluessel);

    private void Verdraengen()
    {
        // Der zuletzt genutzte Eintrag bleibt immer, auch wenn er allein das Budget sprengt.
        while (_reihenfolge.Count > 1 && (_reihenfolge.Count > MaxEintraege || Kosten > MaxKosten))
        {
            var letzter = _reihenfolge.Last!;
            _reihenfolge.RemoveLast();
            _index.Remove(letzter.Value.Schluessel);
            Kosten -= letzter.Value.Kosten;
        }
    }

    private sealed class Eintrag(TSchluessel schluessel, TWert wert, long kosten)
    {
        /// <summary>Schlüssel des Speichereintrags.</summary>
        public TSchluessel Schluessel { get; } = schluessel;

        /// <summary>Gespeicherter Wert des Eintrags.</summary>
        public TWert Wert { get; } = wert;

        /// <summary>Kosten des Speichereintrags.</summary>
        public long Kosten { get; set; } = kosten;
    }
}
