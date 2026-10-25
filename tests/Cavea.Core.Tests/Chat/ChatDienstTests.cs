using Cavea.Core.Chat;
using Cavea.Core.Emotes;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using Cavea.Core.Tests.Twitch.Hilfen;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Chat;

public sealed class ChatDienstTests : IAsyncDisposable
{
    private static readonly Kanal Kanal = new("4711", "papaplatte", "Papaplatte");
    private static readonly Kanal Zweiter = new("4712", "zweiter", "Zweiter");

    private readonly FakeTimeProvider _zeit = new(TestWerte.Start);
    private readonly FalscheWebSocketFabrik _fabrik = new();
    private readonly ITwitchAnmeldung _anmeldung = TestWerte.Anmeldung();
    private readonly IHelixClient _helix = Substitute.For<IHelixClient>();
    private readonly IEmoteAnbieter _siebenTv = Anbieter(EmoteQuelle.SiebenTv);
    private readonly IEmoteAnbieter _bttv = Anbieter(EmoteQuelle.Bttv);
    private readonly ChatDienst _chat;
    private readonly List<ChatEreignis> _ereignisse = [];

    public ChatDienstTests()
    {
        _helix.GlobaleBadgesAsync(Arg.Any<CancellationToken>()).Returns([Satz("premium", "1", "Prime"), Satz("subscriber", "0", "Abo global")]);
        _helix.KanalBadgesAsync(Kanal.Id, Arg.Any<CancellationToken>()).Returns([Satz("subscriber", "0", "Abo Papaplatte")]);
        _helix.KanalBadgesAsync(Zweiter.Id, Arg.Any<CancellationToken>()).Returns([]);
        _helix.NutzerEmotesAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns([TwitchEmotes.Erstellen("25", "Kappa", animiert: false)]);

        _siebenTv.GlobaleAsync(Arg.Any<CancellationToken>()).Returns([Emote("7g", "Global7", EmoteQuelle.SiebenTv), Emote("7h", "Hut", EmoteQuelle.SiebenTv, nullbreite: true)]);
        _siebenTv.KanalAsync(Kanal.Id, Arg.Any<CancellationToken>()).Returns([Emote("7k", "KEKW", EmoteQuelle.SiebenTv)]);
        _bttv.GlobaleAsync(Arg.Any<CancellationToken>()).Returns([Emote("bg", "KEKW", EmoteQuelle.Bttv), Emote("bk", "Kappa", EmoteQuelle.Bttv)]);
        _bttv.KanalAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([]);

        _chat = new ChatDienst(
            _anmeldung, _helix, [_bttv, _siebenTv], TestWerte.Einstellungen(hervorhebungen: ["kuchen"]), _fabrik, _zeit, NullLogger<ChatDienst>.Instance);
        _chat.EreignisEmpfangen += (_, ereignis) =>
        {
            lock (_ereignisse)
                _ereignisse.Add(ereignis);
        };
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _chat.DisposeAsync();

    [Fact]
    public async Task VerbindenOhneAnmeldungScheitert()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _anmeldung.Zugang.Returns((TwitchZugang?)null);

        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => _chat.VerbindenAsync(Ct));
        Assert.Equal(0, _fabrik.Anzahl);
    }

    [Fact]
    public async Task BeitretenLaedtKanaldatenUndTrittBei()
    {
        var socket = await VerbindenAsync();

        await _chat.BeitretenAsync(Kanal, Ct);

        await Warten.BisAsync(() => socket.Gesendet.Contains("JOIN #papaplatte"));
        await _helix.Received(1).KanalBadgesAsync(Kanal.Id, Arg.Any<CancellationToken>());
        await _helix.Received(1).NutzerEmotesAsync(Kanal.Id, Arg.Any<CancellationToken>());
        await _siebenTv.Received(1).KanalAsync(Kanal.Id, Arg.Any<CancellationToken>());
        await _bttv.Received(1).KanalAsync(Kanal.Id, Arg.Any<CancellationToken>());
        await _helix.Received(1).GlobaleBadgesAsync(Arg.Any<CancellationToken>());
        await _siebenTv.Received(1).GlobaleAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BeitritteWerdenGezaehlt()
    {
        var socket = await VerbindenAsync();
        await _chat.BeitretenAsync(Kanal, Ct);
        await _chat.BeitretenAsync(Kanal, Ct);

        await _chat.VerlassenAsync(Kanal.Id, Ct);
        await Warten.KurzAsync();
        Assert.DoesNotContain("PART #papaplatte", socket.Gesendet);
        Assert.Single(socket.Gesendet, z => z == "JOIN #papaplatte");

        await _chat.VerlassenAsync(Kanal.Id, Ct);
        await Warten.BisAsync(() => socket.Gesendet.Contains("PART #papaplatte"));
        await _helix.Received(1).KanalBadgesAsync(Kanal.Id, Arg.Any<CancellationToken>());

        // Nach dem Verlassen kommen keine Ereignisse mehr aus dem Kanal.
        socket.Empfange("@id=1;room-id=4711;user-id=5 :anna!anna@anna.tmi.twitch.tv PRIVMSG #papaplatte :hallo\r\n");
        await Warten.KurzAsync();
        Assert.Empty(Ereignisse());
    }

    [Fact]
    public async Task ChatnachrichtMitBadgesEmotesUndHervorhebung()
    {
        var socket = await VerbundenUndBeigetretenAsync();

        socket.Empfange("@badges=subscriber/0,premium/1;color=#1E90FF;display-name=Anna;emotes=25:0-4;id=n1;room-id=4711;tmi-sent-ts=1507246572675;user-id=5 :anna!anna@anna.tmi.twitch.tv PRIVMSG #papaplatte :Kappa KEKW Hut Global7 wer will Kuchen\r\n");

        var nachricht = await EreignisAsync<ChatNachricht>();
        Assert.Equal("4711", nachricht.KanalId);
        Assert.Equal(["Abo Papaplatte", "Prime"], nachricht.Badges.Select(b => b.Titel));
        Assert.Equal(EmoteQuelle.Twitch, EmoteAn(nachricht, 0).Emote.Quelle);
        var kekw = EmoteAn(nachricht, 2);
        Assert.Equal("7k", kekw.Emote.Id);
        Assert.Equal("Hut", Assert.Single(kekw.Ueberlagerungen).Name);
        Assert.Equal("7g", EmoteAn(nachricht, 4).Emote.Id);
        Assert.True(nachricht.IstHervorgehoben);
    }

    [Fact]
    public async Task EigenerNameHebtHervor()
    {
        var socket = await VerbundenUndBeigetretenAsync();

        socket.Empfange("@id=n1;room-id=4711;user-id=5 :anna!anna@anna.tmi.twitch.tv PRIVMSG #papaplatte :@ich schau mal\r\n");

        var nachricht = await EreignisAsync<ChatNachricht>();
        Assert.True(nachricht.IstHervorgehoben);
        Assert.Equal(new ErwaehnungFragment("@ich", "ich"), nachricht.Fragmente[0]);
    }

    [Fact]
    public async Task EigeneNachrichtEntstehtAusUserstate()
    {
        var socket = await VerbundenUndBeigetretenAsync();
        socket.Empfange("@display-name=Anna;id=frage-1;room-id=4711;user-id=5 :anna!anna@anna.tmi.twitch.tv PRIVMSG #papaplatte :wie gehts?\r\n");
        await EreignisAsync<ChatNachricht>();

        // USERSTATE vom Beitritt (ohne id) erzeugt nichts.
        socket.Empfange("@badges=;color=#FF4500;display-name=Ich;emote-sets=0;mod=0;subscriber=0;user-type= :tmi.twitch.tv USERSTATE #papaplatte\r\n");
        await _chat.SendenAsync(Kanal.Id, "Kappa gut KEKW", "frage-1", Ct);

        Assert.Contains("@reply-parent-msg-id=frage-1 PRIVMSG #papaplatte :Kappa gut KEKW", socket.Gesendet);
        socket.Empfange("@badges=premium/1;color=#FF4500;display-name=Ich;emote-sets=0;id=eigen-1;mod=0;subscriber=0;user-type= :tmi.twitch.tv USERSTATE #papaplatte\r\n");

        var eigene = await EreignisAsync<ChatNachricht>(n => n.IstEigene);
        Assert.Equal("eigen-1", eigene.Id);
        Assert.Equal("4711", eigene.KanalId);
        Assert.Equal(new ChatNutzer("1000", "ich", "Ich", "#FF4500"), eigene.Absender);
        Assert.Equal("Prime", Assert.Single(eigene.Badges).Titel);
        Assert.Equal("Kappa gut KEKW", eigene.Rohtext);
        Assert.Equal(EmoteQuelle.Twitch, EmoteAn(eigene, 0).Emote.Quelle);
        Assert.Equal(EmoteQuelle.SiebenTv, EmoteAn(eigene, 2).Emote.Quelle);
        Assert.Equal(new Antwortbezug("frage-1", "anna", "Anna", "wie gehts?"), eigene.Antwort);
        Assert.Equal(2, Ereignisse().Count);
    }

    [Fact]
    public async Task AbgewieseneNachrichtBekommtKeinEchoUndVerschiebtNichts()
    {
        var socket = await VerbundenUndBeigetretenAsync();

        await _chat.SendenAsync(Kanal.Id, "eins", null, Ct);
        socket.Empfange("@msg-id=msg_duplicate :tmi.twitch.tv NOTICE #papaplatte :Your message was not sent because it is identical to the previous one you sent, less than 30 seconds ago.\r\n");
        var meldung = await EreignisAsync<Systemmeldung>();
        Assert.Equal("4711", meldung.KanalId);
        Assert.StartsWith("Your message was not sent", meldung.Text, StringComparison.Ordinal);

        _zeit.Advance(TimeSpan.FromSeconds(1));
        await _chat.SendenAsync(Kanal.Id, "zwei", null, Ct);
        socket.Empfange("@display-name=Ich;id=eigen-2 :tmi.twitch.tv USERSTATE #papaplatte\r\n");

        Assert.Equal("zwei", (await EreignisAsync<ChatNachricht>()).Rohtext);
    }

    [Fact]
    public async Task VerwaisteAusstehendeNachrichtenVerfallen()
    {
        var socket = await VerbundenUndBeigetretenAsync();

        await _chat.SendenAsync(Kanal.Id, "still verworfen", null, Ct);
        _zeit.Advance(ChatDienst.EigeneNachrichtFrist + TimeSpan.FromSeconds(1));
        await _chat.SendenAsync(Kanal.Id, "angekommen", null, Ct);
        socket.Empfange("@display-name=Ich;id=eigen-3 :tmi.twitch.tv USERSTATE #papaplatte\r\n");

        Assert.Equal("angekommen", (await EreignisAsync<ChatNachricht>()).Rohtext);
    }

    [Fact]
    public async Task ZuLangeNachrichtWirdAbgelehnt()
    {
        var socket = await VerbundenUndBeigetretenAsync();
        var gesendetVorher = socket.Gesendet.Count;

        var fehler = await Assert.ThrowsAsync<TwitchFehler>(() => _chat.SendenAsync(Kanal.Id, new string('a', 501), null, Ct));

        Assert.Contains("501", fehler.Message, StringComparison.Ordinal);
        Assert.Equal(gesendetVorher, socket.Gesendet.Count);

        // 500 Emojis sind 500 Codepoints und damit erlaubt.
        await _chat.SendenAsync(Kanal.Id, string.Concat(Enumerable.Repeat("😀", 500)), null, Ct);
    }

    [Fact]
    public async Task SendenOhneVerbindungOderBeitrittScheitert()
    {
        await Assert.ThrowsAsync<TwitchFehler>(() => _chat.SendenAsync(Kanal.Id, "hallo", null, Ct));

        await VerbindenAsync();
        await Assert.ThrowsAsync<TwitchFehler>(() => _chat.SendenAsync(Kanal.Id, "hallo", null, Ct));
    }

    [Fact]
    public async Task WeitereKommandosWerdenAbgebildet()
    {
        var socket = await VerbundenUndBeigetretenAsync();

        socket.Empfange(
            "@emote-only=0;followers-only=-1;r9k=0;room-id=4711;slow=0;subs-only=0 :tmi.twitch.tv ROOMSTATE #papaplatte\r\n" +
            "@room-id=4711;slow=30 :tmi.twitch.tv ROOMSTATE #papaplatte\r\n" +
            "@login=anna;room-id=;target-msg-id=n9;tmi-sent-ts=1642720582342 :tmi.twitch.tv CLEARMSG #papaplatte :weg\r\n" +
            "@ban-duration=60;room-id=4711;target-user-id=5;tmi-sent-ts=1642719320727 :tmi.twitch.tv CLEARCHAT #papaplatte :anna\r\n" +
            @"@display-name=Anna;id=u1;login=anna;msg-id=sub;room-id=4711;system-msg=Anna\ssubscribed.;tmi-sent-ts=1507246572675;user-id=5 :tmi.twitch.tv USERNOTICE #papaplatte" + "\r\n");

        await Warten.BisAsync(() => Ereignisse().Count == 5);
        var ereignisse = Ereignisse();
        Assert.Equal(TimeSpan.FromSeconds(30), Assert.IsType<RaumStatus>(ereignisse[1]).Langsammodus);
        Assert.Null(((RaumStatus)ereignisse[1]).NurFollowerAb);
        Assert.Equal("n9", Assert.IsType<NachrichtGeloescht>(ereignisse[2]).NachrichtId);
        Assert.Equal("4711", ereignisse[2].KanalId);
        Assert.Equal(TimeSpan.FromMinutes(1), Assert.IsType<ChatGeleert>(ereignisse[3]).Dauer);
        Assert.Equal("Anna subscribed.", Assert.IsType<ChatHinweis>(ereignisse[4]).Systemtext);
    }

    [Fact]
    public async Task NachNeuaufbauWirdAllenKanaelenWiederBeigetreten()
    {
        var erster = await VerbundenUndBeigetretenAsync();
        await _chat.BeitretenAsync(Zweiter, Ct);

        erster.Abbrechen();

        await Warten.BisAsync(() => _fabrik.Anzahl == 2, () => _zeit.Advance(TimeSpan.FromMilliseconds(250)));
        await Warten.BisAsync(() => _fabrik.Letzter.Gesendet.Count >= 3);
        var zweiter = _fabrik.Letzter;
        zweiter.Empfange(":tmi.twitch.tv 001 ich :Welcome, GLHF!\r\n");

        await Warten.BisAsync(() => zweiter.Gesendet.Contains("JOIN #papaplatte") && zweiter.Gesendet.Contains("JOIN #zweiter"));
        Assert.Equal(VerbindungsZustand.Verbunden, _chat.Zustand);
    }

    [Fact]
    public async Task EmotesFuerVereintAlleQuellenOhneDoppelteNamen()
    {
        await VerbundenUndBeigetretenAsync();

        var emotes = _chat.EmotesFuer(Kanal.Id);

        Assert.Equal(["Kappa", "KEKW", "Global7", "Hut"], emotes.Select(e => e.Name));
        Assert.Equal(EmoteQuelle.Twitch, emotes.First(e => e.Name == "Kappa").Quelle);
        Assert.Equal(EmoteQuelle.SiebenTv, emotes.First(e => e.Name == "KEKW").Quelle);

        Assert.Equal(["Global7", "Hut", "KEKW", "Kappa"], _chat.EmotesFuer("unbekannt").Select(e => e.Name));
    }

    [Fact]
    public async Task GlobaleDatenWerdenAlleDreissigMinutenAufgefrischt()
    {
        await VerbundenUndBeigetretenAsync();
        await _helix.Received(1).GlobaleBadgesAsync(Arg.Any<CancellationToken>());

        // In Schritten vorstellen: Die Auffrischschleife legt ihren Timer erst nach dem ersten Laden an.
        await Warten.BisAsync(() => Aufrufe(_helix, nameof(IHelixClient.KanalBadgesAsync)) >= 2, () => _zeit.Advance(TimeSpan.FromMinutes(5)));
        Assert.True(Aufrufe(_helix, nameof(IHelixClient.GlobaleBadgesAsync)) >= 2);
        Assert.True(Aufrufe(_siebenTv, nameof(IEmoteAnbieter.KanalAsync)) >= 2);
        Assert.True(_zeit.GetUtcNow() - TestWerte.Start >= ChatDienst.Auffrischintervall);
    }

    [Fact]
    public async Task AusfallBeimAuffrischenLaesstBekannteEmotesStehen()
    {
        await VerbundenUndBeigetretenAsync();
        _siebenTv.GlobaleAsync(Arg.Any<CancellationToken>()).Returns([]);

        await Warten.BisAsync(() => Aufrufe(_siebenTv, nameof(IEmoteAnbieter.GlobaleAsync)) >= 2, () => _zeit.Advance(TimeSpan.FromMinutes(5)));
        await Warten.KurzAsync();

        Assert.Contains(_chat.EmotesFuer(Kanal.Id), e => e.Name == "Global7");
    }

    [Fact]
    public async Task FehlgeschlageneGlobaleBadgesWerdenNachEinerMinuteNeuGeladen()
    {
        _helix.GlobaleBadgesAsync(Arg.Any<CancellationToken>()).Returns<IReadOnlyList<BadgeSatz>>(_ => throw new HelixFehler(0, "offline"));
        await VerbundenUndBeigetretenAsync();

        await Warten.BisAsync(() => Aufrufe(_helix, nameof(IHelixClient.GlobaleBadgesAsync)) >= 2, () => _zeit.Advance(TimeSpan.FromSeconds(10)));
        Assert.True(_zeit.GetUtcNow() - TestWerte.Start < ChatDienst.Auffrischintervall);
    }

    [Fact]
    public async Task AbmeldenTrenntDenChat()
    {
        await VerbundenUndBeigetretenAsync();

        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _anmeldung.Zugang.Returns((TwitchZugang?)null);
        _anmeldung.ZugangGeaendert += Raise.Event();

        await Warten.BisAsync(() => _chat.Zustand == VerbindungsZustand.Getrennt);
    }

    [Fact]
    public async Task TokenErneuerungLaesstDieVerbindungStehen()
    {
        await VerbundenUndBeigetretenAsync();

        _anmeldung.Zugang.Returns(TestWerte.Zugang(TestWerte.Start.AddHours(8), "zugriff-2"));
        _anmeldung.ZugangGeaendert += Raise.Event();
        await Warten.KurzAsync();

        Assert.Equal(VerbindungsZustand.Verbunden, _chat.Zustand);
        Assert.Equal(1, _fabrik.Anzahl);
    }

    [Fact]
    public async Task GescheiterteChatAnmeldungErscheintAlsSystemmeldung()
    {
        await VerbundenUndBeigetretenAsync();

        _fabrik.Letzter.Empfange(":tmi.twitch.tv RECONNECT\r\n");
        await Warten.BisAsync(() => _fabrik.Anzahl == 2 && _fabrik.Letzter.Gesendet.Count >= 3);
        _fabrik.Letzter.Empfange(":tmi.twitch.tv NOTICE * :Login authentication failed\r\n");
        await Warten.BisAsync(() => _fabrik.Anzahl == 3 && _fabrik.Letzter.Gesendet.Count >= 3);
        _fabrik.Letzter.Empfange(":tmi.twitch.tv NOTICE * :Login authentication failed\r\n");

        var meldung = await EreignisAsync<Systemmeldung>();
        Assert.Equal("4711", meldung.KanalId);
        await Warten.BisAsync(() => _chat.Zustand == VerbindungsZustand.Getrennt);
    }

    private async Task<FalscherWebSocket> VerbindenAsync()
    {
        var verbinden = _chat.VerbindenAsync(Ct);
        await Warten.BisAsync(() => _fabrik.Anzahl == 1 && _fabrik.Letzter.Gesendet.Count >= 3);
        var socket = _fabrik.Letzter;
        socket.Empfange(":tmi.twitch.tv 001 ich :Welcome, GLHF!\r\n");
        await verbinden;
        return socket;
    }

    private async Task<FalscherWebSocket> VerbundenUndBeigetretenAsync()
    {
        var socket = await VerbindenAsync();
        await _chat.BeitretenAsync(Kanal, Ct);
        await Warten.BisAsync(() => socket.Gesendet.Contains("JOIN #papaplatte"));
        return socket;
    }

    private async Task<T> EreignisAsync<T>(Func<T, bool>? bedingung = null)
        where T : ChatEreignis
    {
        T? gefunden = null;
        await Warten.BisAsync(() => (gefunden = Ereignisse().OfType<T>().LastOrDefault(e => bedingung?.Invoke(e) ?? true)) is not null, beschreibung: typeof(T).Name);
        return gefunden!;
    }

    private List<ChatEreignis> Ereignisse()
    {
        lock (_ereignisse)
            return [.. _ereignisse];
    }

    private static int Aufrufe(object ersatz, string methode) =>
        ersatz.ReceivedCalls().Count(aufruf => aufruf.GetMethodInfo().Name == methode);

    private static EmoteFragment EmoteAn(ChatNachricht nachricht, int index) => Assert.IsType<EmoteFragment>(nachricht.Fragmente[index]);

    private static IEmoteAnbieter Anbieter(EmoteQuelle quelle)
    {
        var anbieter = Substitute.For<IEmoteAnbieter>();
        anbieter.Quelle.Returns(quelle);
        return anbieter;
    }

    private static Emote Emote(string id, string name, EmoteQuelle quelle, bool nullbreite = false) =>
        new(id, name, quelle, new Uri($"https://cdn.test/{id}/1"), new Uri($"https://cdn.test/{id}/2"), new Uri($"https://cdn.test/{id}/4"), false, nullbreite);

    private static BadgeSatz Satz(string satz, string version, string titel) =>
        new(satz, [new BadgeVersion(version, titel, new Uri($"https://cdn.test/{satz}/1"), new Uri($"https://cdn.test/{satz}/2"), new Uri($"https://cdn.test/{satz}/3"))]);
}
