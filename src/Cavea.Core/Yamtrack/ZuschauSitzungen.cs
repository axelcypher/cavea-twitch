using Cavea.Core.Kanaele;

namespace Cavea.Core.Yamtrack;

/// <summary>
/// Minutenbuchhaltung und Sitzungsverlauf je Player, ohne Ein- und Ausgabe. Jeder offene Player (Stream-Tab oder
/// Kachel) zählt für sich: Ein Multiview mit drei spielenden Kacheln sammelt dreimal Minuten.
/// </summary>
/// <remarks>
/// <para>Gezählt wird nur echte Wiedergabe: <see cref="Abspielzustand.Spielt"/> voll, <see cref="Abspielzustand.Puffert"/>
/// nach echter Wiedergabe höchstens <see cref="PufferKulanz"/> lang (kurze Aussetzer ja, Dauerpuffern nein).</para>
/// <para>Eine Sitzung endet, wenn der Player schließt, der Stream neu startet (neue Stream-ID) oder die Pause länger als
/// <see cref="HoechstePause"/> dauert. Berichte gehen bei der ersten vollen Minute, danach höchstens alle
/// <see cref="Berichtsabstand"/> (plus Takt, also spätestens nach fünf Minuten), bei Kategoriewechsel, beim Anhalten und
/// beim Sitzungsende raus, jeweils nur, wenn die kumulativen Minuten gestiegen sind.</para>
/// <para>Nicht threadsicher; der Aufrufer serialisiert.</para>
/// </remarks>
internal sealed class ZuschauSitzungen
{
    /// <summary>Abstand regelmäßiger Berichte; mit dem 30-Sekunden-Takt liegen nie mehr als fünf Minuten zwischen zwei Berichten.</summary>
    public static readonly TimeSpan Berichtsabstand = TimeSpan.FromSeconds(270);

    /// <summary>Längere Pausen beenden die Sitzung (API-Vertrag).</summary>
    public static readonly TimeSpan HoechstePause = TimeSpan.FromMinutes(30);

    /// <summary>So lange zählt Puffern nach echter Wiedergabe mit; was länger hängt, ist Dauerpuffern.</summary>
    public static readonly TimeSpan PufferKulanz = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Größte Lücke zwischen zwei Fortschreibungen, die noch als durchgehende Wiedergabe gilt. Größere Lücken (Standby,
    /// verstellte Uhr) zählen nicht, denn der Takt schreibt im Betrieb alle 30 Sekunden fort.
    /// </summary>
    public static readonly TimeSpan HoechsteLuecke = TimeSpan.FromMinutes(2);

    private readonly Dictionary<string, Stelle> _stellen = new(StringComparer.Ordinal);
    private readonly Func<string, string?> _profilbild;
    private readonly Func<string> _neueSitzungsId;

    /// <param name="profilbild">Liefert die Profilbild-Adresse eines Kanals (Kanal-ID), falls schon bekannt.</param>
    /// <param name="neueSitzungsId">Erzeugt Sitzungskennungen; Standard „cavea-“ plus GUID (38 Zeichen).</param>
    public ZuschauSitzungen(Func<string, string?> profilbild, Func<string>? neueSitzungsId = null)
    {
        ArgumentNullException.ThrowIfNull(profilbild);
        _profilbild = profilbild;
        _neueSitzungsId = neueSitzungsId ?? (() => $"cavea-{Guid.NewGuid():N}");
    }

    /// <summary>Zahl der Player, die gerade zählen.</summary>
    public int ZaehlendeStellen(DateTimeOffset jetzt) => _stellen.Values.Count(s => s.Sitzung is not null && Zaehlt(s, jetzt));

    /// <summary>Übernimmt den Zustand aller offenen Player; fehlende gelten als geschlossen.</summary>
    /// <returns>Fällige Berichte in Entstehungsreihenfolge.</returns>
    public List<ScrobbleBericht> Abgleichen(IReadOnlyList<Abspielstelle> stellen, DateTimeOffset jetzt)
    {
        ArgumentNullException.ThrowIfNull(stellen);
        var berichte = new List<ScrobbleBericht>();
        var neu = new Dictionary<string, Abspielstelle>(StringComparer.Ordinal);
        foreach (var stelle in stellen)
            neu[stelle.StelleId] = stelle;

        foreach (var (id, stelle) in _stellen.ToList())
        {
            if (neu.TryGetValue(id, out var aktuell) && aktuell.Kanal.Id == stelle.Kanal.Id)
                continue;
            Fortschreiben(stelle, jetzt);
            SitzungBeenden(stelle, jetzt, berichte);
            _stellen.Remove(id);
        }

        foreach (var aktuell in neu.Values)
        {
            if (!_stellen.TryGetValue(aktuell.StelleId, out var stelle))
            {
                stelle = new Stelle(aktuell.StelleId, aktuell.Kanal, jetzt);
                _stellen.Add(stelle.Id, stelle);
            }

            var warZaehlend = Zaehlt(stelle, stelle.StandSeit);
            Fortschreiben(stelle, jetzt);
            stelle.Kanal = aktuell.Kanal;
            LiveUebernehmen(stelle, aktuell.Live, jetzt, berichte);
            ZustandUebernehmen(stelle, aktuell.Zustand, jetzt);
            Pruefen(stelle, jetzt, warZaehlend, berichte);
        }

        return berichte;
    }

    /// <summary>Regelmäßiger Takt: schreibt Minuten fort, beendet zu lange Pausen und meldet fällige Stände.</summary>
    public List<ScrobbleBericht> Takt(DateTimeOffset jetzt)
    {
        var berichte = new List<ScrobbleBericht>();
        foreach (var stelle in _stellen.Values)
        {
            var warZaehlend = Zaehlt(stelle, stelle.StandSeit);
            Fortschreiben(stelle, jetzt);
            Pruefen(stelle, jetzt, warZaehlend, berichte);
        }

        return berichte;
    }

    /// <summary>Beendet alle Sitzungen (App beendet sich, Scrobbling ausgeschaltet).</summary>
    public List<ScrobbleBericht> AlleBeenden(DateTimeOffset jetzt)
    {
        var berichte = new List<ScrobbleBericht>();
        foreach (var stelle in _stellen.Values)
        {
            Fortschreiben(stelle, jetzt);
            SitzungBeenden(stelle, jetzt, berichte);
        }

        _stellen.Clear();
        return berichte;
    }

    /// <summary>
    /// Noch nicht gemeldete Stände der laufenden Sitzungen, als wären sie ihr letzter Bericht. Nur zum Sichern gegen
    /// Abstürze; verändert nichts.
    /// </summary>
    public List<ScrobbleBericht> OffeneStaende()
    {
        var staende = new List<ScrobbleBericht>();
        foreach (var stelle in _stellen.Values)
        {
            if (stelle.Sitzung is not { } sitzung)
                continue;
            var minuten = Minuten(sitzung, ende: true);
            if (minuten >= 1 && minuten > sitzung.GemeldeteMinuten)
                staende.Add(BerichtBauen(stelle, sitzung, minuten));
        }

        return staende;
    }

    private static bool Zaehlt(Stelle stelle, DateTimeOffset zeitpunkt) => stelle.Zustand switch
    {
        Abspielzustand.Spielt => true,
        Abspielzustand.Puffert => stelle.HatGespielt && stelle.PufferSeit is { } seit && zeitpunkt - seit < PufferKulanz,
        _ => false,
    };

    /// <summary>Bucht die Zeit seit der letzten Fortschreibung im bisherigen Zustand.</summary>
    private static void Fortschreiben(Stelle stelle, DateTimeOffset jetzt)
    {
        var von = stelle.StandSeit;
        var dauer = jetzt - von;
        if (dauer <= TimeSpan.Zero)
            return;
        stelle.StandSeit = jetzt;
        if (dauer > HoechsteLuecke || stelle.Sitzung is not { } sitzung)
            return;

        var gezaehlt = stelle.Zustand switch
        {
            Abspielzustand.Spielt => dauer,
            Abspielzustand.Puffert when stelle.HatGespielt && stelle.PufferSeit is { } seit =>
                TimeSpan.FromTicks(Math.Clamp((seit + PufferKulanz - von).Ticks, 0, dauer.Ticks)),
            _ => TimeSpan.Zero,
        };
        if (gezaehlt <= TimeSpan.Zero)
            return;

        sitzung.Gesehen += gezaehlt;
        sitzung.ZuletztGesehen = von + gezaehlt;
    }

    private void LiveUebernehmen(Stelle stelle, LiveStatus? live, DateTimeOffset jetzt, List<ScrobbleBericht> berichte)
    {
        stelle.Live = live;
        if (live is not { IstLive: true } || stelle.Sitzung is not { } sitzung)
            return;

        if (live.StreamId is { } streamId && sitzung.StreamId is { } bisher && !string.Equals(streamId, bisher, StringComparison.Ordinal))
        {
            // Neuer Stream desselben Kanals: neue Sitzung (beginnt in Pruefen, sobald der Player zählt).
            SitzungBeenden(stelle, jetzt, berichte);
            return;
        }

        sitzung.StreamId ??= live.StreamId;
        sitzung.StreamTitel = live.Titel ?? sitzung.StreamTitel;
        if (live.KategorieId is { } kategorie && !string.Equals(kategorie, sitzung.KategorieId, StringComparison.Ordinal))
        {
            // Die bisherigen Minuten gehören zur alten Kategorie: erst melden, dann wechseln.
            if (sitzung.KategorieId is not null)
                Melden(stelle, sitzung, jetzt, ende: false, berichte);
            sitzung.KategorieId = kategorie;
            sitzung.KategorieName = live.Kategorie;
        }
    }

    private static void ZustandUebernehmen(Stelle stelle, Abspielzustand zustand, DateTimeOffset jetzt)
    {
        if (zustand == stelle.Zustand)
            return;

        switch (zustand)
        {
            case Abspielzustand.Spielt:
                stelle.HatGespielt = true;
                stelle.PufferSeit = null;
                break;
            case Abspielzustand.Puffert:
                stelle.PufferSeit = jetzt;
                break;
            default:
                // Nach Abbruch oder Neustart zählt erst wieder echte Wiedergabe, kein Anfangspuffern.
                stelle.HatGespielt = false;
                stelle.PufferSeit = null;
                break;
        }

        stelle.Zustand = zustand;
    }

    private void Pruefen(Stelle stelle, DateTimeOffset jetzt, bool warZaehlend, List<ScrobbleBericht> berichte)
    {
        var zaehlt = Zaehlt(stelle, jetzt);
        if (stelle.Sitzung is { } alt && jetzt - alt.ZuletztGesehen > HoechstePause)
            SitzungBeenden(stelle, jetzt, berichte);

        if (zaehlt && stelle.Sitzung is null)
            stelle.Sitzung = NeueSitzung(stelle, jetzt);

        if (stelle.Sitzung is not { } sitzung)
            return;

        if (warZaehlend && !zaehlt)
            Melden(stelle, sitzung, jetzt, ende: false, berichte);
        else if (zaehlt && (sitzung.LetzterBericht is not { } letzter || jetzt - letzter >= Berichtsabstand))
            Melden(stelle, sitzung, jetzt, ende: false, berichte);
    }

    private Sitzung NeueSitzung(Stelle stelle, DateTimeOffset jetzt)
    {
        var live = stelle.Live is { IstLive: true } l ? l : null;
        return new Sitzung(_neueSitzungsId(), jetzt)
        {
            KategorieId = live?.KategorieId,
            KategorieName = live?.Kategorie,
            StreamId = live?.StreamId,
            StreamTitel = live?.Titel,
        };
    }

    private void SitzungBeenden(Stelle stelle, DateTimeOffset jetzt, List<ScrobbleBericht> berichte)
    {
        if (stelle.Sitzung is not { } sitzung)
            return;
        Melden(stelle, sitzung, jetzt, ende: true, berichte);
        stelle.Sitzung = null;
    }

    private void Melden(Stelle stelle, Sitzung sitzung, DateTimeOffset jetzt, bool ende, List<ScrobbleBericht> berichte)
    {
        var minuten = Minuten(sitzung, ende);
        if (minuten < 1 || minuten <= sitzung.GemeldeteMinuten)
            return;
        berichte.Add(BerichtBauen(stelle, sitzung, minuten));
        sitzung.GemeldeteMinuten = minuten;
        sitzung.LetzterBericht = jetzt;
    }

    private ScrobbleBericht BerichtBauen(Stelle stelle, Sitzung sitzung, int minuten) => new(
        sitzung.Id,
        stelle.Kanal.Id,
        stelle.Kanal.Login,
        stelle.Kanal.Anzeigename,
        _profilbild(stelle.Kanal.Id),
        minuten,
        sitzung.GestartetAm,
        sitzung.ZuletztGesehen,
        sitzung.KategorieId,
        sitzung.KategorieName,
        sitzung.StreamId,
        sitzung.StreamTitel);

    /// <summary>Laufend abgerundet; zum Sitzungsende kaufmännisch gerundet, damit im Mittel keine Sekunden verloren gehen.</summary>
    private static int Minuten(Sitzung sitzung, bool ende)
    {
        var minuten = sitzung.Gesehen.TotalMinutes;
        var gerundet = ende ? Math.Round(minuten, MidpointRounding.AwayFromZero) : Math.Floor(minuten);
        return (int)Math.Min(gerundet, int.MaxValue);
    }

    private sealed class Stelle(string id, Kanal kanal, DateTimeOffset jetzt)
    {
        public string Id { get; } = id;

        public Kanal Kanal { get; set; } = kanal;

        public Abspielzustand Zustand { get; set; } = Abspielzustand.Steht;

        /// <summary>Bis hierhin ist die Zeit gebucht.</summary>
        public DateTimeOffset StandSeit { get; set; } = jetzt;

        public DateTimeOffset? PufferSeit { get; set; }

        /// <summary>Ob seit dem letzten Stillstand echt abgespielt wurde; nur dann zählt kurzes Puffern.</summary>
        public bool HatGespielt { get; set; }

        public LiveStatus? Live { get; set; }

        public Sitzung? Sitzung { get; set; }
    }

    private sealed class Sitzung(string id, DateTimeOffset gestartetAm)
    {
        public string Id { get; } = id;

        public DateTimeOffset GestartetAm { get; } = gestartetAm;

        public TimeSpan Gesehen { get; set; }

        public int GemeldeteMinuten { get; set; }

        public DateTimeOffset? LetzterBericht { get; set; }

        public DateTimeOffset ZuletztGesehen { get; set; } = gestartetAm;

        public string? KategorieId { get; set; }

        public string? KategorieName { get; set; }

        public string? StreamId { get; set; }

        public string? StreamTitel { get; set; }
    }
}
