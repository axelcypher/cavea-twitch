using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Yamtrack;
using EinstellungenDaten = Cavea.Core.Einstellungen.Einstellungen;

namespace Cavea.Core.Tests.Yamtrack;

internal static class YamtrackWerte
{
    public static readonly Kanal Xqc = new("71092938", "xqc", "xQc");
    public static readonly Kanal Papaplatte = new("50985620", "papaplatte", "Papaplatte");
    public static readonly Kanal Zweiter = new("12345", "zweiter", "Zweiter");

    public static LiveStatus Live(Kanal kanal, string streamId = "40000000001", string kategorieId = "509658", string kategorie = "Just Chatting", string titel = "Titel") =>
        new(kanal.Id, true, titel, kategorie, 100, TestWerte.Start, kategorieId, streamId);

    public static Abspielstelle Stelle(string id, Kanal kanal, Abspielzustand zustand, LiveStatus? live = null) =>
        new(id, kanal, zustand, live ?? Live(kanal));

    /// <summary>Fortlaufende Sitzungskennungen „s1“, „s2“ … für vorhersagbare Tests.</summary>
    public static Func<string> Kennungen()
    {
        var nummer = 0;
        return () => $"s{Interlocked.Increment(ref nummer)}";
    }
}

/// <summary>Einstellungen im Speicher, die <see cref="IEinstellungen.Geaendert"/> auslösen.</summary>
internal sealed class SpeicherEinstellungen : IEinstellungen
{
    private EinstellungenDaten _aktuell;

    public SpeicherEinstellungen(EinstellungenDaten aktuell) => _aktuell = aktuell;

    public EinstellungenDaten Aktuell => Volatile.Read(ref _aktuell);

    public event EventHandler? Geaendert;

    public Task LadenAsync(CancellationToken ct) => Task.CompletedTask;

    public Task AendernAsync(Func<EinstellungenDaten, EinstellungenDaten> aenderung, CancellationToken ct)
    {
        Volatile.Write(ref _aktuell, aenderung(Aktuell));
        Geaendert?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }
}

internal sealed class SpeicherTokenSpeicher(string? token) : IYamtrackTokenSpeicher
{
    public string? Token { get; private set; } = token;

    public Task<string?> LadenAsync(CancellationToken ct) => Task.FromResult(Token);

    public Task SpeichernAsync(string? token, CancellationToken ct)
    {
        Token = token;
        return Task.CompletedTask;
    }
}

/// <summary>Yamtrack ohne Netz: zeichnet Berichte auf und scheitert auf Wunsch.</summary>
internal sealed class FalscherYamtrackClient : IYamtrackClient
{
    private readonly Lock _sperre = new();
    private readonly List<ScrobbleBericht> _gesendet = [];
    private int _kontoAbfragen;

    public YamtrackKonto Konto { get; set; } = new("ich", 3, ["game", "twitch"]);

    /// <summary>Wird beim Senden geworfen, solange gesetzt.</summary>
    public YamtrackFehler? Fehler { get; set; }

    public IReadOnlyList<ScrobbleBericht> Gesendet
    {
        get
        {
            lock (_sperre)
                return [.. _gesendet];
        }
    }

    public int KontoAbfragen => Volatile.Read(ref _kontoAbfragen);

    public int Versuche { get; private set; }

    public Task<YamtrackKonto> KontoAbfragenAsync(Uri adresse, string token, CancellationToken ct)
    {
        Interlocked.Increment(ref _kontoAbfragen);
        if (Fehler is { Art: not YamtrackFehlerArt.Abgelehnt } fehler)
            throw fehler;
        return Task.FromResult(Konto);
    }

    public Task ScrobbelnAsync(Uri adresse, string token, ScrobbleBericht bericht, CancellationToken ct)
    {
        lock (_sperre)
        {
            Versuche++;
            if (Fehler is { } fehler)
                throw fehler;
            _gesendet.Add(bericht);
        }

        return Task.CompletedTask;
    }
}
