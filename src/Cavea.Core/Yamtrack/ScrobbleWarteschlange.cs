namespace Cavea.Core.Yamtrack;

/// <summary>
/// Noch nicht angekommene Berichte in Sendereihenfolge, dazu die ungemeldeten Stände laufender Sitzungen.
/// Weil der Server kumulativ zählt, genügt je Sitzung der neueste Stand; getrennt bleiben nur Berichte mit
/// unterschiedlicher Kategorie, damit jede Kategorie ihre Minuten behält.
/// </summary>
/// <remarks>Nicht threadsicher; der Aufrufer serialisiert.</remarks>
internal sealed class ScrobbleWarteschlange
{
    /// <summary>Obergrenze gegen unbegrenztes Wachsen bei dauerhaft unerreichbarem Server; die ältesten fallen heraus.</summary>
    public const int HoechsteLaenge = 2000;

    private readonly List<ScrobbleBericht> _berichte = [];
    private List<ScrobbleBericht> _offen = [];

    public int Anzahl => _berichte.Count;

    public IReadOnlyList<ScrobbleBericht> Berichte => [.. _berichte];

    public IReadOnlyList<ScrobbleBericht> Offen => [.. _offen];

    /// <summary>Der als Nächstes zu sendende Bericht.</summary>
    public ScrobbleBericht? Naechster => _berichte.Count > 0 ? _berichte[0] : null;

    /// <summary>Reiht einen Bericht ein; ersetzt den letzten derselben Sitzung, wenn die Kategorie gleich ist.</summary>
    /// <returns>Ob sich die Warteschlange geändert hat.</returns>
    public bool Einreihen(ScrobbleBericht bericht)
    {
        ArgumentNullException.ThrowIfNull(bericht);
        _offen.RemoveAll(o => o.SitzungsId == bericht.SitzungsId && o.Minuten <= bericht.Minuten);

        var letzter = _berichte.FindLastIndex(b => b.SitzungsId == bericht.SitzungsId);
        if (letzter >= 0 && string.Equals(_berichte[letzter].KategorieId, bericht.KategorieId, StringComparison.Ordinal))
        {
            if (bericht.Minuten < _berichte[letzter].Minuten || _berichte[letzter] == bericht)
                return false;
            _berichte[letzter] = bericht;
            return true;
        }

        _berichte.Add(bericht);
        if (_berichte.Count > HoechsteLaenge)
            _berichte.RemoveRange(0, _berichte.Count - HoechsteLaenge);
        return true;
    }

    /// <summary>
    /// Entfernt einen gesendeten Bericht. Wurde er inzwischen durch einen neueren Stand ersetzt, bleibt der neuere stehen.
    /// </summary>
    /// <returns>Ob etwas entfernt wurde.</returns>
    public bool Entfernen(ScrobbleBericht bericht)
    {
        var index = _berichte.IndexOf(bericht);
        if (index < 0)
            return false;
        _berichte.RemoveAt(index);
        return true;
    }

    /// <summary>Ersetzt die gesicherten Stände laufender Sitzungen.</summary>
    /// <returns>Ob sie sich geändert haben.</returns>
    public bool OffenSetzen(IReadOnlyList<ScrobbleBericht> offen)
    {
        ArgumentNullException.ThrowIfNull(offen);
        if (offen.SequenceEqual(_offen))
            return false;
        _offen = [.. offen];
        return true;
    }

    public WarteschlangenDatei AlsDatei() => new() { Berichte = [.. _berichte], Offen = [.. _offen] };

    /// <summary>
    /// Übernimmt eine gespeicherte Warteschlange. Gesicherte Stände laufender Sitzungen stammen aus einem früheren Lauf;
    /// ihre Sitzungen sind vorbei, also werden sie zu deren letztem Bericht.
    /// </summary>
    public void Laden(WarteschlangenDatei datei)
    {
        ArgumentNullException.ThrowIfNull(datei);
        foreach (var bericht in (datei.Berichte ?? []).Concat(datei.Offen ?? []))
        {
            if (IstGueltig(bericht))
                Einreihen(bericht);
        }
    }

    private static bool IstGueltig(ScrobbleBericht? bericht) =>
        bericht is not null
        && !string.IsNullOrWhiteSpace(bericht.SitzungsId)
        && !string.IsNullOrWhiteSpace(bericht.KanalId)
        && !string.IsNullOrWhiteSpace(bericht.Login)
        && bericht.Minuten >= 1;
}
