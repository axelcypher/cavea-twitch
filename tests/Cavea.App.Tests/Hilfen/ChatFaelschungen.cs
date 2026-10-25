using Cavea.App.Anmeldung;
using Cavea.App.Bilder;
using Cavea.App.Chat;
using Cavea.App.Infrastruktur;
using Cavea.App.Streams;
using Cavea.Core.Chat;
using Cavea.Core.Emotes;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cavea.App.Tests.Hilfen;

/// <summary>Chat-Dienst im Speicher: zeichnet Beitritte und Sendungen auf, meldet Ereignisse auf Wunsch.</summary>
internal sealed class FakeChatDienst : IChatDienst
{
    public VerbindungsZustand Zustand { get; private set; } = VerbindungsZustand.Verbunden;

    public event EventHandler? ZustandGeaendert;

    public event EventHandler<ChatEreignis>? EreignisEmpfangen;

    public List<string> Beitritte { get; } = [];

    public List<string> Austritte { get; } = [];

    public List<(string KanalId, string Text, string? AntwortAuf)> Gesendet { get; } = [];

    public Exception? SendenFehler { get; set; }

    public Exception? BeitretenFehler { get; set; }

    public List<Emote> Emotes { get; } = [];

    public int AnzahlVerbinden { get; private set; }

    public void ZustandSetzen(VerbindungsZustand zustand)
    {
        Zustand = zustand;
        ZustandGeaendert?.Invoke(this, EventArgs.Empty);
    }

    public void Melden(ChatEreignis ereignis) => EreignisEmpfangen?.Invoke(this, ereignis);

    public Task VerbindenAsync(CancellationToken ct)
    {
        AnzahlVerbinden++;
        return Task.CompletedTask;
    }

    public Task BeitretenAsync(Kanal kanal, CancellationToken ct)
    {
        if (BeitretenFehler is { } fehler)
            return Task.FromException(fehler);
        Beitritte.Add(kanal.Id);
        return Task.CompletedTask;
    }

    public Task VerlassenAsync(string kanalId, CancellationToken ct)
    {
        Austritte.Add(kanalId);
        return Task.CompletedTask;
    }

    public Task SendenAsync(string kanalId, string text, string? antwortAufNachrichtId, CancellationToken ct)
    {
        if (SendenFehler is { } fehler)
            return Task.FromException(fehler);
        Gesendet.Add((kanalId, text, antwortAufNachrichtId));
        return Task.CompletedTask;
    }

    public IReadOnlyCollection<Emote> EmotesFuer(string kanalId) => Emotes;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Bildcache ohne Netz: liefert je Adresse einen Eintrag, der nie lädt.</summary>
internal sealed class FakeBildCache : IBildCache
{
    private readonly Dictionary<Uri, BildEintrag> _eintraege = [];

    public BildEintrag Holen(Uri adresse)
    {
        if (!_eintraege.TryGetValue(adresse, out var eintrag))
            _eintraege[adresse] = eintrag = new BildEintrag(adresse, null, null);
        return eintrag;
    }
}

/// <summary>Bausteine für Chat-Ereignisse.</summary>
internal static class Chatdaten
{
    public static readonly DateTimeOffset Zeit = new(2026, 10, 25, 20, 0, 0, TimeSpan.Zero);

    public static ChatNutzer Nutzer(string login, string? anzeigename = null, string? farbe = null) =>
        new($"id-{login}", login, anzeigename ?? char.ToUpperInvariant(login[0]) + login[1..], farbe);

    public static ChatNachricht Nachricht(
        string kanalId,
        string id,
        string text,
        ChatNutzer? von = null,
        bool aktion = false,
        Antwortbezug? antwort = null,
        IReadOnlyList<Fragment>? fragmente = null) =>
        new(
            id,
            kanalId,
            Zeit,
            von ?? Nutzer("zuschauer"),
            [],
            fragmente ?? [new TextFragment(text)],
            text,
            aktion,
            false,
            false,
            false,
            0,
            antwort);

    public static Emote Emote(string name, EmoteQuelle quelle = EmoteQuelle.SiebenTv, bool nullbreite = false) =>
        new(
            name,
            name,
            quelle,
            new Uri($"https://cdn.test/{name}/1x"),
            new Uri($"https://cdn.test/{name}/2x"),
            new Uri($"https://cdn.test/{name}/4x"),
            false,
            nullbreite);
}

/// <summary>Baut Chat-Tabs und den Chat-Bereich mit gefälschten Diensten.</summary>
internal sealed class ChatUmgebung
{
    public FakeChatDienst Chat { get; } = new();

    public FakeEinstellungen Einstellungen { get; } = new();

    public FakeBildCache Bilder { get; } = new();

    public SofortUiThread Ui { get; } = new();

    public Microsoft.Extensions.Time.Testing.FakeTimeProvider Zeit { get; } = new(Chatdaten.Zeit);

    public IDialogDienst Dialoge { get; } = Substitute.For<IDialogDienst>();

    public IKanalOeffner KanalOeffner { get; } = Substitute.For<IKanalOeffner>();

    public IHelixClient Helix { get; } = Substitute.For<IHelixClient>();

    public IZwischenablage Zwischenablage { get; } = Substitute.For<IZwischenablage>();

    public IBrowserStarter Browser { get; } = Substitute.For<IBrowserStarter>();

    public ChatDarstellung Darstellung { get; } = new();

    /// <summary>API-Anmeldung; anfangs angemeldet.</summary>
    public ITwitchAnmeldung Anmeldung { get; } = AngemeldeteAnmeldung();

    public IApiAnmeldung ApiAnmeldung { get; } = Substitute.For<IApiAnmeldung>();

    public static ITwitchAnmeldung AngemeldeteAnmeldung()
    {
        var anmeldung = Substitute.For<ITwitchAnmeldung>();
        anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        anmeldung.Zugang.Returns(new TwitchZugang("t", null, DateTimeOffset.MaxValue, [], "1", "ich", "Ich"));
        return anmeldung;
    }

    public ChatBereichViewModel Bereich()
    {
        var bereich = new ChatBereichViewModel(
            Chat,
            Anmeldung,
            ApiAnmeldung,
            Einstellungen,
            new ChatZeilenFabrik(Bilder),
            Darstellung,
            Bilder,
            Helix,
            Dialoge,
            KanalOeffner,
            Zwischenablage,
            Browser,
            Ui,
            Zeit,
            NullLogger<ChatBereichViewModel>.Instance);
        bereich.Starten();
        return bereich;
    }

    public ChatTabViewModel Tab(Kanal kanal, int puffer = 50, bool automatisch = false)
    {
        var umgebung = Substitute.For<IChatTabUmgebung>();
        umgebung.Puffer.Returns(puffer);
        var dienste = new ChatTabDienste(Chat, new ChatZeilenFabrik(Bilder), Darstellung, Zwischenablage, Browser, Bilder, Zeit, NullLogger.Instance);
        return new ChatTabViewModel(kanal, automatisch, dienste, umgebung) { IstVerbunden = true };
    }
}
