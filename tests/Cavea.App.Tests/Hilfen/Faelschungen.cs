using System.Windows.Controls;
using Cavea.App.Streams;
using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Core.Updates;
using Cavea.Core.Yamtrack;
using Cavea.Wiedergabe.Mpv;
using Cavea.Wiedergabe.Stream;
using NSubstitute;

namespace Cavea.App.Tests.Hilfen;

/// <summary>Einstellungen im Speicher; Änderungen wirken sofort und melden <see cref="Geaendert"/>.</summary>
internal sealed class FakeEinstellungen : IEinstellungen
{
    public FakeEinstellungen(Einstellungen? anfang = null) => Aktuell = anfang ?? new Einstellungen();

    public Einstellungen Aktuell { get; private set; }

    public int AnzahlAenderungen { get; private set; }

    /// <summary>Wenn gesetzt, scheitert jedes Speichern mit diesem Fehler (etwa eine gesperrte Datei).</summary>
    public Exception? Schreibfehler { get; set; }

    public event EventHandler? Geaendert;

    public Task LadenAsync(CancellationToken ct) => Task.CompletedTask;

    public Task AendernAsync(Func<Einstellungen, Einstellungen> aenderung, CancellationToken ct)
    {
        if (Schreibfehler is not null)
            return Task.FromException(Schreibfehler);
        Aktuell = aenderung(Aktuell);
        AnzahlAenderungen++;
        Geaendert?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }
}

/// <summary>Kanalliste im Speicher.</summary>
internal sealed class FakeKanalliste : IKanalliste
{
    private readonly List<Kanal> _eintraege = [];
    private readonly HashSet<string> _autostart = new(StringComparer.Ordinal);

    public FakeKanalliste(params Kanal[] kanaele) => _eintraege.AddRange(kanaele);

    public IReadOnlyList<Kanal> Eintraege => _eintraege.ToArray();

    public IReadOnlySet<string> Autostart => _autostart.ToHashSet(StringComparer.Ordinal);

    public event EventHandler? Geaendert;

    public Task LadenAsync(CancellationToken ct) => Task.CompletedTask;

    public Task HinzufuegenAsync(Kanal kanal, CancellationToken ct)
    {
        if (_eintraege.All(k => k.Id != kanal.Id))
            _eintraege.Add(kanal);
        Geaendert?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task EntfernenAsync(string kanalId, CancellationToken ct)
    {
        _eintraege.RemoveAll(k => k.Id == kanalId);
        _autostart.Remove(kanalId);
        Geaendert?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task AutostartSetzenAsync(string kanalId, bool an, CancellationToken ct)
    {
        if (_eintraege.Any(k => k.Id == kanalId) && (an ? _autostart.Add(kanalId) : _autostart.Remove(kanalId)))
            Geaendert?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task VerschiebenAsync(string kanalId, int neuePosition, CancellationToken ct)
    {
        var index = _eintraege.FindIndex(k => k.Id == kanalId);
        if (index >= 0)
        {
            var kanal = _eintraege[index];
            _eintraege.RemoveAt(index);
            _eintraege.Insert(Math.Clamp(neuePosition, 0, _eintraege.Count), kanal);
        }

        Geaendert?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }
}

/// <summary>Live-Status im Speicher.</summary>
internal sealed class FakeLiveStatus : ILiveStatusDienst
{
    private readonly Dictionary<string, LiveStatus> _aktuell = [];

    public IReadOnlyDictionary<string, LiveStatus> Aktuell => new Dictionary<string, LiveStatus>(_aktuell);

    public IReadOnlyList<string> Beobachtet { get; private set; } = [];

    public int AnzahlBeobachten { get; private set; }

    public int AnzahlAktualisieren { get; private set; }

    public bool Gestartet { get; private set; }

    public event EventHandler? Geaendert;

    public void Live(string kanalId, string titel = "Titel", string kategorie = "Just Chatting", int zuschauer = 100)
    {
        _aktuell[kanalId] = new LiveStatus(kanalId, true, titel, kategorie, zuschauer, DateTimeOffset.UnixEpoch);
        Geaendert?.Invoke(this, EventArgs.Empty);
    }

    public void Offline(string kanalId)
    {
        _aktuell[kanalId] = LiveStatus.Offline(kanalId);
        Geaendert?.Invoke(this, EventArgs.Empty);
    }

    public void Starten() => Gestartet = true;

    public void Beobachten(IEnumerable<string> kanalIds)
    {
        Beobachtet = kanalIds.ToArray();
        AnzahlBeobachten++;
    }

    public Task AktualisierenAsync(CancellationToken ct)
    {
        AnzahlAktualisieren++;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>mpv-Steuerelement für Tests: ein echtes WPF-Element (umhängbar), das Klicks auf Wunsch meldet.</summary>
internal sealed class FakeMpvHost : Border, IMpvFenster, IDisposable
{
    public nint Fensterhandle => 1;

    public bool Entsorgt { get; private set; }

    public event EventHandler? HandleErzeugt;

    public event EventHandler? Doppelklick;

    public event EventHandler? Klick;

    public void Klicken() => Klick?.Invoke(this, EventArgs.Empty);

    public void Doppelklicken() => Doppelklick?.Invoke(this, EventArgs.Empty);

    public void HandleMelden() => HandleErzeugt?.Invoke(this, EventArgs.Empty);

    public void Dispose() => Entsorgt = true;
}

/// <summary>mpv-Fenster ohne WPF, für ViewModel-Tests auf beliebigen Threads.</summary>
internal sealed class FakeMpvFenster : IMpvFenster, IDisposable
{
    public nint Fensterhandle => 1;

    public bool Entsorgt { get; private set; }

    public event EventHandler? HandleErzeugt;

    public event EventHandler? Doppelklick;

    public event EventHandler? Klick;

    public bool HatAbonnenten => Klick is not null || Doppelklick is not null;

    public void Klicken() => Klick?.Invoke(this, EventArgs.Empty);

    public void Doppelklicken() => Doppelklick?.Invoke(this, EventArgs.Empty);

    public void HandleMelden() => HandleErzeugt?.Invoke(this, EventArgs.Empty);

    public void Dispose() => Entsorgt = true;
}

internal sealed class FakeMpvFensterFabrik(Func<IMpvFenster>? erzeugen = null) : IMpvFensterFabrik
{
    public List<IMpvFenster> Erzeugt { get; } = [];

    public IMpvFenster Erzeugen()
    {
        var fenster = erzeugen?.Invoke() ?? new FakeMpvFenster();
        Erzeugt.Add(fenster);
        return fenster;
    }
}

/// <summary>Wiedergabe, die Aufrufe mitschreibt und Zustände auf Wunsch meldet.</summary>
internal sealed class FakeWiedergabe(Kanal kanal) : IStreamWiedergabe
{
    public Kanal Kanal { get; } = kanal;

    public WiedergabeZustand Zustand { get; private set; } = WiedergabeZustand.Wartet;

    public string? Fehlermeldung { get; private set; }

    public event EventHandler? ZustandGeaendert;

    public int Lautstaerke { get; set; }

    public bool Stumm { get; set; }

    public bool Sichtbar { get; set; } = true;

    public string Qualitaet { get; private set; } = "best";

    public IReadOnlyList<string> VerfuegbareQualitaeten { get; private set; } = [];

    public List<IMpvFenster> GestartetMit { get; } = [];

    public int AnzahlNeustarts { get; private set; }

    public List<string> GesetzteQualitaeten { get; } = [];

    public bool Entsorgt { get; private set; }

    public Task StartenAsync(IMpvFenster fenster, CancellationToken ct)
    {
        GestartetMit.Add(fenster);
        return Task.CompletedTask;
    }

    public Task QualitaetSetzenAsync(string qualitaet, CancellationToken ct)
    {
        GesetzteQualitaeten.Add(qualitaet);
        Qualitaet = qualitaet;
        return Task.CompletedTask;
    }

    public Task NeuStartenAsync(CancellationToken ct)
    {
        AnzahlNeustarts++;
        return Task.CompletedTask;
    }

    public void Melden(WiedergabeZustand zustand, string? fehler = null, IReadOnlyList<string>? qualitaeten = null)
    {
        Zustand = zustand;
        Fehlermeldung = fehler;
        if (qualitaeten is not null)
            VerfuegbareQualitaeten = qualitaeten;
        ZustandGeaendert?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Wird beim Freigeben aufgerufen, etwa um die Reihenfolge zu prüfen.</summary>
    public Action? BeimFreigeben { get; set; }

    public ValueTask DisposeAsync()
    {
        BeimFreigeben?.Invoke();
        Entsorgt = true;
        Zustand = WiedergabeZustand.Beendet;
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakeWiedergabeFabrik : IStreamWiedergabeFabrik
{
    public List<FakeWiedergabe> Erzeugt { get; } = [];

    public string? Problem { get; set; }

    /// <summary>Wird von <see cref="Erzeugen"/> geworfen, solange gesetzt.</summary>
    public Exception? Fehler { get; set; }

    public bool IstBereit(out string? problem)
    {
        problem = Problem;
        return Problem is null;
    }

    public IStreamWiedergabe Erzeugen(Kanal kanal)
    {
        if (Fehler is not null)
            throw Fehler;
        var wiedergabe = new FakeWiedergabe(kanal);
        Erzeugt.Add(wiedergabe);
        return wiedergabe;
    }

    public FakeWiedergabe Fuer(string kanalId) => Erzeugt.Single(w => w.Kanal.Id == kanalId);
}

/// <summary>Testkanäle.</summary>
internal static class TestKanaele
{
    public static Kanal A { get; } = new("1", "alpha", "Alpha");

    public static Kanal B { get; } = new("2", "beta", "Beta");

    public static Kanal C { get; } = new("3", "gamma", "Gamma");

    public static Kanal D { get; } = new("4", "delta", "Delta");
}

/// <summary>Ein <see cref="IYamtrackScrobbler"/>, der nur aufzeichnet, was die Oberfläche übergibt.</summary>
internal static class FakeYamtrack
{
    public static IYamtrackScrobbler Scrobbler(YamtrackZustand zustand = YamtrackZustand.Aus, string text = "Yamtrack aus")
    {
        var scrobbler = Substitute.For<IYamtrackScrobbler>();
        scrobbler.Status.Returns(new YamtrackStatus(zustand, text, 0));
        return scrobbler;
    }
}

internal static class FakeUpdates
{
    /// <summary>Ein Update-Dienst ohne Netz mit dem gegebenen Stand (Standard: ruhend, nichts verfügbar).</summary>
    public static IUpdateDienst Dienst(UpdateStatus? status = null)
    {
        var dienst = Substitute.For<IUpdateDienst>();
        dienst.Status.Returns(status ?? new UpdateStatus { Aktuell = "1.0.0", Aktiv = true });
        return dienst;
    }
}
