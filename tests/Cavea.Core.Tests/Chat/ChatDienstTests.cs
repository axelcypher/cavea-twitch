using Cavea.Core.Chat;
using Cavea.Core.Chat.Irc;
using Cavea.Core.Emotes;
using Cavea.Core.Kanaele;
using Cavea.Core.Tests.Hilfen;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Cavea.Core.Tests.Chat;

public sealed class ChatDienstTests : IAsyncDisposable
{
    private const string Willkommen = ":tmi.twitch.tv 001 ich :Welcome, GLHF!\r\n";

    private static readonly Kanal Kanal = new("4711", "papaplatte", "Papaplatte");
    private static readonly Kanal Zweiter = new("4712", "zweiter", "Zweiter");

    private readonly TestUhr _zeit = new();
    private readonly FalscheWebSocketFabrik _fabrik = new();
    private readonly ITwitchAnmeldung _anmeldung = TestWerte.Anmeldung();
    private readonly IHelixClient _helix = Substitute.For<IHelixClient>();
    private readonly IEmoteAnbieter _siebenTv = Substitute.For<IEmoteAnbieter>();
    private readonly ChatDienst _chat;
    private readonly List<ChatEreignis> _ereignisse = [];
    private readonly Zustandsverlauf _zustand;

    public ChatDienstTests()
    {
        _helix.GlobaleBadgesAsync(Arg.Any<CancellationToken>()).Returns([Satz("premium", "1", "Prime"), Satz("subscriber", "0", "Abo global")]);
        _helix.KanalBadgesAsync(Kanal.Id, Arg.Any<CancellationToken>()).Returns([Satz("subscriber", "0", "Abo Papaplatte")]);
        _helix.KanalBadgesAsync(Zweiter.Id, Arg.Any<CancellationToken>()).Returns([]);
        _helix.NutzerEmotesAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns([TwitchEmotes.Erstellen("25", "Kappa", animiert: false)]);

        _siebenTv.Quelle.Returns(EmoteQuelle.SiebenTv);
        _siebenTv.GlobaleAsync(Arg.Any<CancellationToken>()).Returns([Emote("7g", "Global7"), Emote("7h", "Hut", nullbreite: true)]);
        _siebenTv.KanalAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([Emote("7k", "KEKW")]);

        _chat = new ChatDienst(
            _anmeldung, _helix, [_siebenTv], TestWerte.Einstellungen(hervorhebungen: ["kuchen"]), _fabrik, _zeit, NullLogger<ChatDienst>.Instance);
        _chat.EreignisEmpfangen += (_, ereignis) =>
        {
            lock (_ereignisse)
                _ereignisse.Add(ereignis);
        };
        _zustand = new Zustandsverlauf(() => _chat.Zustand);
        _chat.ZustandGeaendert += _zustand.Geaendert;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _chat.DisposeAsync();

    [Fact]
    public async Task Verbinden_ohne_Anmeldung_scheitert()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _anmeldung.Zugang.Returns((TwitchZugang?)null);

        await Assert.ThrowsAsync<TwitchAnmeldeFehler>(() => _chat.VerbindenAsync(Ct));
        Assert.Equal(0, _fabrik.Anzahl);
    }

    [Fact]
    public async Task Beitreten_laedt_Kanaldaten_und_tritt_bei()
    {
        var socket = await VerbindenAsync();

        await _chat.BeitretenAsync(Kanal, Ct);

        Assert.Contains("JOIN #papaplatte", socket.Gesendet);
        await _helix.Received(1).KanalBadgesAsync(Kanal.Id, Arg.Any<CancellationToken>());
        await _siebenTv.Received(1).KanalAsync(Kanal.Id, Arg.Any<CancellationToken>());
        Assert.Equal(["Kappa", "KEKW", "Global7", "Hut"], _chat.EmotesFuer(Kanal.Id).Select(e => e.Name));
    }

    [Fact]
    public async Task Verbinden_nach_abgemeldetem_Start_laedt_Badges_und_eigene_Emotes_sofort()
    {
        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _anmeldung.Zugang.Returns((TwitchZugang?)null);
        await _chat.BeitretenAsync(Kanal, Ct);
        Assert.DoesNotContain(_chat.EmotesFuer(Kanal.Id), e => e.Name == "Kappa");
        Assert.Empty(_helix.ReceivedCalls());

        _anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        _anmeldung.Zugang.Returns(TestWerte.Zugang(TestWerte.Start.AddHours(4)));
        var socket = await VerbindenAsync();

        // Ohne Zeitablauf, also nicht erst im Auffrischtakt.
        Assert.Equal(TestWerte.Start, _zeit.GetUtcNow());
        await _helix.Received(1).GlobaleBadgesAsync(Arg.Any<CancellationToken>());
        await _helix.Received(1).KanalBadgesAsync(Kanal.Id, Arg.Any<CancellationToken>());
        Assert.Contains(_chat.EmotesFuer(Kanal.Id), e => e.Name == "Kappa");
        await socket.GesendetAsync(z => z == "JOIN #papaplatte", "Beitritt nach dem Verbinden");
    }

    [Fact]
    public async Task Beitritte_werden_gezaehlt()
    {
        var socket = await VerbindenAsync();
        await _chat.BeitretenAsync(Kanal, Ct);
        await _chat.BeitretenAsync(Kanal, Ct);

        await _chat.VerlassenAsync(Kanal.Id, Ct);
        Assert.DoesNotContain("PART #papaplatte", socket.Gesendet);
        Assert.Single(socket.Gesendet, z => z == "JOIN #papaplatte");

        await _chat.VerlassenAsync(Kanal.Id, Ct);
        Assert.Contains("PART #papaplatte", socket.Gesendet);
        await _helix.Received(1).KanalBadgesAsync(Kanal.Id, Arg.Any<CancellationToken>());

        // Nach dem Verlassen kommen keine Ereignisse mehr aus dem Kanal.
        await socket.EmpfangeUndWarteAsync("@id=1;room-id=4711;user-id=5 :anna!anna@anna.tmi.twitch.tv PRIVMSG #papaplatte :hallo\r\n");
        Assert.Empty(Ereignisse());
    }

    [Fact]
    public async Task Chatnachricht_mit_Badges_Emotes_und_Hervorhebung()
    {
        var socket = await VerbundenUndBeigetretenAsync();

        await socket.EmpfangeUndWarteAsync("@badges=subscriber/0,premium/1;color=#1E90FF;display-name=Anna;emotes=25:0-4;id=n1;room-id=4711;tmi-sent-ts=1507246572675;user-id=5 :anna!anna@anna.tmi.twitch.tv PRIVMSG #papaplatte :Kappa KEKW Hut Global7 wer will Kuchen\r\n");

        var nachricht = Assert.IsType<ChatNachricht>(Assert.Single(Ereignisse()));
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
    public async Task Eigener_Name_hebt_hervor()
    {
        var socket = await VerbundenUndBeigetretenAsync();

        await socket.EmpfangeUndWarteAsync("@id=n1;room-id=4711;user-id=5 :anna!anna@anna.tmi.twitch.tv PRIVMSG #papaplatte :@ich schau mal\r\n");

        var nachricht = Assert.IsType<ChatNachricht>(Assert.Single(Ereignisse()));
        Assert.True(nachricht.IstHervorgehoben);
        Assert.Equal(new ErwaehnungFragment("@ich", "ich"), nachricht.Fragmente[0]);
    }

    [Fact]
    public async Task Eigene_Nachricht_entsteht_aus_Userstate()
    {
        var socket = await VerbundenUndBeigetretenAsync();
        await socket.EmpfangeUndWarteAsync("@display-name=Anna;id=frage-1;room-id=4711;user-id=5 :anna!anna@anna.tmi.twitch.tv PRIVMSG #papaplatte :wie gehts?\r\n");

        // USERSTATE vom Beitritt (ohne id) erzeugt nichts.
        await socket.EmpfangeUndWarteAsync("@badges=;color=#FF4500;display-name=Ich;emote-sets=0;mod=0;subscriber=0;user-type= :tmi.twitch.tv USERSTATE #papaplatte\r\n");
        Assert.Single(Ereignisse());

        await _chat.SendenAsync(Kanal.Id, "Kappa gut KEKW", "frage-1", Ct);
        Assert.Contains("@reply-parent-msg-id=frage-1 PRIVMSG #papaplatte :Kappa gut KEKW", socket.Gesendet);
        await socket.EmpfangeUndWarteAsync("@badges=premium/1;color=#FF4500;display-name=Ich;emote-sets=0;id=eigen-1;mod=0;subscriber=0;user-type= :tmi.twitch.tv USERSTATE #papaplatte\r\n");

        var eigene = Assert.IsType<ChatNachricht>(Ereignisse()[^1]);
        Assert.True(eigene.IstEigene);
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

    [Theory]
    [InlineData("msg_duplicate")]
    [InlineData("msg_ratelimit")]
    [InlineData("unrecognized_cmd")]
    public async Task Abgewiesene_Nachricht_bekommt_kein_Echo_und_verschiebt_nichts(string msgId)
    {
        var socket = await VerbundenUndBeigetretenAsync();

        await _chat.SendenAsync(Kanal.Id, "eins", null, Ct);
        await socket.EmpfangeUndWarteAsync($"@msg-id={msgId} :tmi.twitch.tv NOTICE #papaplatte :Your message was not sent.\r\n");
        var meldung = Assert.IsType<Systemmeldung>(Assert.Single(Ereignisse()));
        Assert.Equal("4711", meldung.KanalId);

        _zeit.Advance(TimeSpan.FromSeconds(1));
        await _chat.SendenAsync(Kanal.Id, "zwei", null, Ct);
        await socket.EmpfangeUndWarteAsync("@display-name=Ich;id=eigen-2 :tmi.twitch.tv USERSTATE #papaplatte\r\n");

        Assert.Equal("zwei", Assert.IsType<ChatNachricht>(Ereignisse()[^1]).Rohtext);
    }

    [Theory]
    [InlineData("/w anna hallo")]
    [InlineData("/ban troll")]
    [InlineData(".timeout troll 600")]
    [InlineData("/me")]
    public async Task Chat_Befehle_ausser_me_werden_abgelehnt(string text)
    {
        var socket = await VerbundenUndBeigetretenAsync();
        var vorher = socket.Gesendet.Count;

        var fehler = await Assert.ThrowsAsync<TwitchFehler>(() => _chat.SendenAsync(Kanal.Id, text, null, Ct));

        Assert.Equal(ChatDienst.BefehlNichtUnterstuetzt, fehler.Message);
        Assert.Equal(vorher, socket.Gesendet.Count);
    }

    [Theory]
    [InlineData("/me winkt")]
    [InlineData("... na gut")]
    [InlineData("/ kein Befehl")]
    [InlineData(".5 Punkte")]
    public async Task Me_und_gewoehnlicher_Text_gehen_durch(string text)
    {
        var socket = await VerbundenUndBeigetretenAsync();

        await _chat.SendenAsync(Kanal.Id, text, null, Ct);

        Assert.Equal($"PRIVMSG #papaplatte :{text}", socket.Gesendet[^1]);
    }

    [Fact]
    public async Task Verwaiste_ausstehende_Nachrichten_verfallen_ab_dem_Senden()
    {
        var socket = await VerbundenUndBeigetretenAsync();

        await _chat.SendenAsync(Kanal.Id, "still verworfen", null, Ct);
        _zeit.Advance(ChatDienst.EigeneNachrichtFrist + TimeSpan.FromSeconds(1));
        await _chat.SendenAsync(Kanal.Id, "angekommen", null, Ct);
        await socket.EmpfangeUndWarteAsync("@display-name=Ich;id=eigen-3 :tmi.twitch.tv USERSTATE #papaplatte\r\n");

        Assert.Equal("angekommen", Assert.IsType<ChatNachricht>(Assert.Single(Ereignisse())).Rohtext);
    }

    [Fact]
    public async Task Zu_lange_Nachricht_wird_abgelehnt()
    {
        var socket = await VerbundenUndBeigetretenAsync();
        var vorher = socket.Gesendet.Count;

        var fehler = await Assert.ThrowsAsync<TwitchFehler>(() => _chat.SendenAsync(Kanal.Id, new string('a', ChatRegeln.MaxZeichen + 1), null, Ct));

        Assert.Contains("501", fehler.Message, StringComparison.Ordinal);
        Assert.Equal(vorher, socket.Gesendet.Count);

        // 500 Emojis sind 500 Codepoints und damit erlaubt.
        await _chat.SendenAsync(Kanal.Id, string.Concat(Enumerable.Repeat("😀", ChatRegeln.MaxZeichen)), null, Ct);
    }

    [Fact]
    public async Task Senden_ohne_Verbindung_oder_Beitritt_scheitert()
    {
        await Assert.ThrowsAsync<TwitchFehler>(() => _chat.SendenAsync(Kanal.Id, "hallo", null, Ct));

        await VerbindenAsync();
        await Assert.ThrowsAsync<TwitchFehler>(() => _chat.SendenAsync(Kanal.Id, "hallo", null, Ct));
    }

    [Fact]
    public async Task Weitere_Kommandos_werden_abgebildet()
    {
        var socket = await VerbundenUndBeigetretenAsync();

        await socket.EmpfangeUndWarteAsync(
            "@emote-only=0;followers-only=-1;r9k=0;room-id=4711;slow=0;subs-only=0 :tmi.twitch.tv ROOMSTATE #papaplatte\r\n" +
            "@room-id=4711;slow=30 :tmi.twitch.tv ROOMSTATE #papaplatte\r\n" +
            "@login=anna;room-id=;target-msg-id=n9;tmi-sent-ts=1642720582342 :tmi.twitch.tv CLEARMSG #papaplatte :weg\r\n" +
            "@ban-duration=60;room-id=4711;target-user-id=5;tmi-sent-ts=1642719320727 :tmi.twitch.tv CLEARCHAT #papaplatte :anna\r\n" +
            @"@display-name=Anna;id=u1;login=anna;msg-id=sub;room-id=4711;system-msg=Anna\ssubscribed.;tmi-sent-ts=1507246572675;user-id=5 :tmi.twitch.tv USERNOTICE #papaplatte" + "\r\n");

        var ereignisse = Ereignisse();
        Assert.Equal(5, ereignisse.Count);
        Assert.Equal(TimeSpan.FromSeconds(30), Assert.IsType<RaumStatus>(ereignisse[1]).Langsammodus);
        Assert.Null(((RaumStatus)ereignisse[1]).NurFollowerAb);
        Assert.Equal("n9", Assert.IsType<NachrichtGeloescht>(ereignisse[2]).NachrichtId);
        Assert.Equal("4711", ereignisse[2].KanalId);
        Assert.Equal(TimeSpan.FromMinutes(1), Assert.IsType<ChatGeleert>(ereignisse[3]).Dauer);
        Assert.Equal("Anna subscribed.", Assert.IsType<ChatHinweis>(ereignisse[4]).Systemtext);
    }

    [Fact]
    public async Task Nach_Neuaufbau_wird_allen_Kanaelen_wieder_beigetreten()
    {
        var erster = await VerbundenUndBeigetretenAsync();
        await _chat.BeitretenAsync(Zweiter, Ct);

        erster.Abbrechen();

        await _zeit.VorstellenZuTimerAsync(rest => rest > TimeSpan.Zero && rest <= IrcVerbindung.BackoffBasis, "Backoff nach dem Abriss");
        var zweiter = await _fabrik.VerbundenAsync(2);
        await zweiter.GesendetAsync(z => z.StartsWith("NICK ", StringComparison.Ordinal), "Anmeldung");
        await zweiter.EmpfangeUndWarteAsync(Willkommen);

        // Der Wiederbeitritt läuft nach „001“ im Hintergrund unter der JOIN-Rate.
        await zweiter.GesendetAsync(z => z == "JOIN #papaplatte", "Wiederbeitritt Papaplatte");
        await zweiter.GesendetAsync(z => z == "JOIN #zweiter", "Wiederbeitritt Zweiter");
        Assert.Equal(VerbindungsZustand.Verbunden, _chat.Zustand);
    }

    [Fact]
    public async Task Abmelden_trennt_den_Chat()
    {
        await VerbundenUndBeigetretenAsync();

        _anmeldung.Zustand.Returns(AnmeldeZustand.Abgemeldet);
        _anmeldung.Zugang.Returns((TwitchZugang?)null);
        _anmeldung.ZugangGeaendert += Raise.Event();

        await _zustand.BisAsync(VerbindungsZustand.Getrennt);
        Assert.True(_fabrik.Letzter.Verworfen);
    }

    [Fact]
    public async Task Token_Erneuerung_laesst_die_Verbindung_stehen()
    {
        await VerbundenUndBeigetretenAsync();

        // Gleicher Nutzer, neues Token: Der Empfänger entscheidet sofort und startet nichts.
        _anmeldung.Zugang.Returns(TestWerte.Zugang(TestWerte.Start.AddHours(8), "zugriff-2"));
        _anmeldung.ZugangGeaendert += Raise.Event();

        Assert.Equal(VerbindungsZustand.Verbunden, _chat.Zustand);
        Assert.Equal(1, _fabrik.Anzahl);
        Assert.False(_fabrik.Letzter.Verworfen);
    }

    [Fact]
    public async Task Anderer_Nutzer_verbindet_neu_und_laedt_seine_Emotes()
    {
        await VerbundenUndBeigetretenAsync();
        _helix.NutzerEmotesAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns([TwitchEmotes.Erstellen("9", "AndererNutzer", animiert: false)]);

        _anmeldung.Zugang.Returns(new TwitchZugang("zugriff-x", "aktualisierung-x", TestWerte.Start.AddHours(4), TwitchBerechtigungen.Alle, "2000", "andere", "Andere"));
        _anmeldung.ZugangGeaendert += Raise.Event();

        var neuer = await _fabrik.VerbundenAsync(2);
        await neuer.GesendetAsync(z => z.StartsWith("NICK ", StringComparison.Ordinal), "Anmeldung");
        await neuer.EmpfangeUndWarteAsync(Willkommen);
        await neuer.GesendetAsync(z => z == "JOIN #papaplatte", "Wiederbeitritt");
        await Warten.BisAsync(() => _chat.EmotesFuer(Kanal.Id).Any(e => e.Name == "AndererNutzer"), "Emotes des neuen Nutzers");
        Assert.True(_fabrik.Sockets[0].Verworfen);
    }

    [Fact]
    public async Task Gescheiterte_Chat_Anmeldung_erscheint_als_Systemmeldung()
    {
        var erster = await VerbundenUndBeigetretenAsync();

        erster.Empfange(":tmi.twitch.tv RECONNECT\r\n");
        var zweiter = await _fabrik.VerbundenAsync(2);
        await zweiter.GesendetAsync(z => z.StartsWith("NICK ", StringComparison.Ordinal), "zweite Anmeldung");
        zweiter.Empfange(":tmi.twitch.tv NOTICE * :Login authentication failed\r\n");
        var dritter = await _fabrik.VerbundenAsync(3);
        await dritter.GesendetAsync(z => z.StartsWith("NICK ", StringComparison.Ordinal), "dritte Anmeldung");
        dritter.Empfange(":tmi.twitch.tv NOTICE * :Login authentication failed\r\n");

        await _zustand.BisAsync(VerbindungsZustand.Getrennt);
        var meldung = Assert.IsType<Systemmeldung>(Assert.Single(Ereignisse()));
        Assert.Equal("4711", meldung.KanalId);
    }

    private async Task<FalscherWebSocket> VerbindenAsync()
    {
        var verbinden = _chat.VerbindenAsync(Ct);
        var socket = await _fabrik.VerbundenAsync(1);
        await socket.GesendetAsync(z => z.StartsWith("NICK ", StringComparison.Ordinal), "Anmeldung");
        await socket.EmpfangeUndWarteAsync(Willkommen);
        await verbinden;
        return socket;
    }

    private async Task<FalscherWebSocket> VerbundenUndBeigetretenAsync()
    {
        var socket = await VerbindenAsync();
        await _chat.BeitretenAsync(Kanal, Ct);
        return socket;
    }

    private List<ChatEreignis> Ereignisse()
    {
        lock (_ereignisse)
            return [.. _ereignisse];
    }

    private static EmoteFragment EmoteAn(ChatNachricht nachricht, int index) => Assert.IsType<EmoteFragment>(nachricht.Fragmente[index]);

    private static Emote Emote(string id, string name, bool nullbreite = false) =>
        new(id, name, EmoteQuelle.SiebenTv, new Uri($"https://cdn.test/{id}/1"), new Uri($"https://cdn.test/{id}/2"), new Uri($"https://cdn.test/{id}/4"), false, nullbreite);

    private static BadgeSatz Satz(string satz, string version, string titel) =>
        new(satz, [new BadgeVersion(version, titel, new Uri($"https://cdn.test/{satz}/1"), new Uri($"https://cdn.test/{satz}/2"), new Uri($"https://cdn.test/{satz}/3"))]);
}
