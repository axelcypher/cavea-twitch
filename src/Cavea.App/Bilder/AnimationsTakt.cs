using Cavea.App.Infrastruktur;

namespace Cavea.App.Bilder;

/// <summary>
/// Gemeinsamer Zeitgeber aller animierten Bilder: ein Takt für alle statt einem Zeitgeber je Bild.
/// Läuft nur, solange mindestens ein animiertes Bild angezeigt wird.
/// </summary>
/// <remarks>Registrieren, Abmelden und <see cref="Takten"/> nur auf dem UI-Thread.</remarks>
public sealed class AnimationsTakt : IDisposable
{
    /// <summary>Taktabstand; GIF-Verzögerungen sind in der Praxis nie kürzer als 20 ms.</summary>
    public static readonly TimeSpan Intervall = TimeSpan.FromMilliseconds(20);

    private readonly TimeProvider _zeit;
    private readonly IUiThread _ui;
    private readonly HashSet<BildEintrag> _aktiv = [];
    private readonly List<BildEintrag> _puffer = [];
    private readonly long _start;
    private readonly Lock _timerSperre = new();
    private ITimer? _timer;
    private int _taktAusstehend;
    private bool _entsorgt;

    /// <summary>Erzeugt den Takt; die gemeinsame Zeitachse beginnt jetzt.</summary>
    public AnimationsTakt(TimeProvider zeit, IUiThread ui)
    {
        _zeit = zeit;
        _ui = ui;
        _start = zeit.GetTimestamp();
    }

    /// <summary>Zahl der gerade animierten Bilder.</summary>
    public int AnzahlAktiv => _aktiv.Count;

    /// <summary>Ob der Zeitgeber gerade läuft.</summary>
    public bool Laeuft
    {
        get
        {
            lock (_timerSperre)
                return _timer is not null;
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Darf auf einem Pool-Thread laufen (Freigabe durch den Container): hält nur den Zeitgeber an und rührt die
    /// Liste der Bilder nicht an, die dem UI-Thread gehört.
    /// </remarks>
    public void Dispose()
    {
        lock (_timerSperre)
        {
            _entsorgt = true;
            _timer?.Dispose();
            _timer = null;
        }
    }

    /// <summary>Schaltet alle aktiven Bilder auf das aktuelle Einzelbild der gemeinsamen Zeitachse.</summary>
    internal void Takten()
    {
        Volatile.Write(ref _taktAusstehend, 0);
        if (_aktiv.Count == 0 || Volatile.Read(ref _entsorgt))
            return;

        var vergangen = _zeit.GetElapsedTime(_start);

        // Kopie, weil Abonnenten beim Neuzeichnen ihr Abo beenden können.
        _puffer.Clear();
        _puffer.AddRange(_aktiv);
        foreach (var eintrag in _puffer)
            eintrag.Takten(vergangen);
        _puffer.Clear();
    }

    internal void Registrieren(BildEintrag eintrag)
    {
        if (_aktiv.Add(eintrag) && _aktiv.Count == 1)
            ZeitgeberStarten();
    }

    internal void Abmelden(BildEintrag eintrag)
    {
        if (_aktiv.Remove(eintrag) && _aktiv.Count == 0)
            ZeitgeberStoppen();
    }

    private void ZeitgeberStarten()
    {
        lock (_timerSperre)
        {
            if (_entsorgt || _timer is not null)
                return;
            _timer = _zeit.CreateTimer(BeiZeitgeber, null, Intervall, Intervall);
        }
    }

    private void ZeitgeberStoppen()
    {
        lock (_timerSperre)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void BeiZeitgeber(object? zustand)
    {
        // Höchstens ein Takt wartet im Dispatcher; ein ausgelasteter UI-Thread wird nicht zugeschüttet.
        if (Interlocked.Exchange(ref _taktAusstehend, 1) == 0)
            _ui.Einreihen(Takten);
    }
}
