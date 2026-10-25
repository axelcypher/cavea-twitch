using System.Windows.Media;

namespace Cavea.App.Bilder;

/// <summary>Ladezustand eines <see cref="BildEintrag"/>.</summary>
public enum BildZustand
{
    /// <summary>Noch nicht angefordert; geladen wird erst, wenn jemand das Bild anzeigt.</summary>
    Neu,
    Laedt,
    Bereit,
    Fehlgeschlagen,
}

/// <summary>
/// Ein Bild aus dem <see cref="IBildCache"/>, gemeinsam genutzt von allen Stellen, die dieselbe Adresse zeigen.
/// Animierte Bilder schalten ihr <see cref="Bild"/> im gemeinsamen <see cref="AnimationsTakt"/> weiter, solange
/// mindestens ein Abonnent sie anzeigt; alle Vorkommen eines Emotes laufen so synchron.
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden.</remarks>
public sealed class BildEintrag
{
    private readonly Action<BildEintrag>? _ladenAnstossen;
    private readonly AnimationsTakt? _takt;
    private BildDaten? _daten;
    private int _frame;
    private int _abonnenten;
    private EventHandler? _geaendert;

    /// <param name="adresse">Bildadresse.</param>
    /// <param name="ladenAnstossen">Startet das Laden, sobald das Bild zum ersten Mal angezeigt wird; null für fertige Einträge.</param>
    /// <param name="takt">Gemeinsamer Takt für Animationen; null, wenn nicht animiert werden soll.</param>
    public BildEintrag(Uri adresse, Action<BildEintrag>? ladenAnstossen, AnimationsTakt? takt)
    {
        ArgumentNullException.ThrowIfNull(adresse);
        Adresse = adresse;
        _ladenAnstossen = ladenAnstossen;
        _takt = takt;
    }

    /// <summary>Adresse der darzustellenden Ressource.</summary>
    public Uri Adresse { get; }

    /// <summary>Aktueller Zustand für die Anzeige.</summary>
    public BildZustand Zustand { get; private set; }

    /// <summary>Aktuell sichtbares Einzelbild oder null, solange nichts geladen ist.</summary>
    public ImageSource? Bild { get; private set; }

    /// <summary>Breite des Bildes in Pixeln.</summary>
    public int PixelBreite => _daten?.PixelBreite ?? 0;

    /// <summary>Höhe des Bildes in Pixeln.</summary>
    public int PixelHoehe => _daten?.PixelHoehe ?? 0;

    /// <summary>Ob das geladene Bild mehrere Einzelbilder hat.</summary>
    public bool IstAnimiert => _daten?.IstAnimiert == true;

    /// <summary>Speicherbedarf für den LRU-Speicher.</summary>
    public long GeschaetzteBytes => _daten?.GeschaetzteBytes ?? 0;

    /// <summary>Zahl der aktuellen Abonnenten (für Tests und den Takt).</summary>
    public int Abonnenten => _abonnenten;

    /// <summary>
    /// Meldet Interesse an: stößt beim ersten Mal das Laden an und hält Animationen am Laufen, bis das
    /// zurückgegebene Abo freigegeben wird. <paramref name="geaendert"/> kommt nach dem Laden und bei jedem neuen Einzelbild.
    /// </summary>
    public IDisposable Abonnieren(EventHandler geaendert)
    {
        ArgumentNullException.ThrowIfNull(geaendert);
        _geaendert += geaendert;
        _abonnenten++;

        if (Zustand == BildZustand.Neu && _ladenAnstossen is not null)
        {
            Zustand = BildZustand.Laedt;
            _ladenAnstossen(this);
        }

        if (_abonnenten == 1 && IstAnimiert)
            _takt?.Registrieren(this);

        return new Abo(this, geaendert);
    }

    /// <summary>Übernimmt das Ergebnis des Ladens; null bedeutet fehlgeschlagen.</summary>
    public void Setzen(BildDaten? daten)
    {
        _daten = daten;
        _frame = 0;
        Bild = daten?.Einzelbilder[0];
        Zustand = daten is null ? BildZustand.Fehlgeschlagen : BildZustand.Bereit;

        if (_abonnenten > 0 && IstAnimiert)
            _takt?.Registrieren(this);

        _geaendert?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Schaltet auf das Einzelbild, das nach <paramref name="vergangen"/> auf der gemeinsamen Zeitachse dran ist.</summary>
    internal void Takten(TimeSpan vergangen)
    {
        if (_daten?.Zeitplan is not { } zeitplan)
            return;

        var frame = zeitplan.FrameBei(vergangen);
        if (frame == _frame)
            return;

        _frame = frame;
        Bild = _daten.Einzelbilder[frame];
        _geaendert?.Invoke(this, EventArgs.Empty);
    }

    private void Abmelden(EventHandler geaendert)
    {
        _geaendert -= geaendert;
        _abonnenten--;
        if (_abonnenten == 0)
            _takt?.Abmelden(this);
    }

    private sealed class Abo(BildEintrag eintrag, EventHandler geaendert) : IDisposable
    {
        private BildEintrag? _eintrag = eintrag;

        /// <summary>Beendet das Abo; ein zweiter Aufruf tut nichts.</summary>
        public void Dispose()
        {
            _eintrag?.Abmelden(geaendert);
            _eintrag = null;
        }
    }
}
