using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Wiedergabe.Mpv;
using Cavea.Wiedergabe.Stream;
using Cavea.Wiedergabe.Streamlink;
using Cavea.Wiedergabe.Tests.Hilfen;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Stream;

public sealed class StreamWiedergabeTests : IAsyncDisposable
{
    private const nint Handle = 0x1234;
    private static readonly Kanal Nooreax = new("172312401", "nooreax", "Nooreax");

    private readonly FakeTimeProvider _zeit = new();
    private readonly StreamlinkAttrappe _streamlink = new();
    private readonly MpvAttrappe _mpv = new();
    private readonly IEinstellungen _einstellungen = Substitute.For<IEinstellungen>();
    private readonly FensterAttrappe _fenster = new();
    private StreamWiedergabe? _wiedergabe;

    public StreamWiedergabeTests()
    {
        _einstellungen.Aktuell.Returns(new Einstellungen
        {
            Qualitaet = "720p60",
            Lautstaerke = 40,
            NiedrigeLatenz = true,
            StreamlinkPfad = @"C:\Tools\streamlink.exe",
        });
        _fenster.HandleErzeugen(Handle);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StreamWiedergabe Wiedergabe => _wiedergabe ??= new StreamWiedergabe(Nooreax, _streamlink, _mpv, _einstellungen, NullLogger.Instance, _zeit);

    public async ValueTask DisposeAsync()
    {
        if (_wiedergabe is not null)
            await _wiedergabe.DisposeAsync();
    }

    [Fact]
    public async Task Vor_dem_Start_wartet_die_Wiedergabe_mit_Werten_aus_den_Einstellungen()
    {
        Assert.Equal(WiedergabeZustand.Wartet, Wiedergabe.Zustand);
        Assert.Equal("720p60", Wiedergabe.Qualitaet);
        Assert.Equal(40, Wiedergabe.Lautstaerke);
        Assert.False(Wiedergabe.Stumm);
        Assert.Empty(Wiedergabe.VerfuegbareQualitaeten);
        Assert.Null(Wiedergabe.Fehlermeldung);
        await Wiedergabe.LeerlaufAbwartenAsync();
        Assert.Empty(_streamlink.Starts);
    }

    [Fact]
    public async Task Start_bindet_mpv_ans_Fenster_startet_Streamlink_und_laedt_die_Adresse()
    {
        await Wiedergabe.StartenAsync(_fenster, Ct);

        var player = Assert.Single(_mpv.Player);
        Assert.Equal(Handle, player.Fensterhandle);
        Assert.Equal(new MpvStart(NiedrigeLatenz: true, Lautstaerke: 40, Stumm: false), player.Start);
        Assert.Equal(WiedergabeZustand.Startet, Wiedergabe.Zustand);

        var start = await StartAbwartenAsync(1);
        Assert.Equal(new StreamlinkAuftrag("nooreax", "720p60", true, @"C:\Tools\streamlink.exe"), start.Auftrag);

        start.Bereitstellen(5000);
        await Warten.BisAsync(() => player.Aufrufe.Contains("laden http://127.0.0.1:5000/"), "mpv lädt die Streamlink-Adresse");
        Assert.Equal(WiedergabeZustand.Startet, Wiedergabe.Zustand);

        player.SpieltAb();
        await ZustandAbwartenAsync(WiedergabeZustand.Spielt);
        Assert.Null(Wiedergabe.Fehlermeldung);
    }

    [Fact]
    public async Task Start_wartet_auf_das_Fensterhandle()
    {
        var fenster = new FensterAttrappe();

        var start = Wiedergabe.StartenAsync(fenster, Ct);
        await Wiedergabe.LeerlaufAbwartenAsync();

        Assert.False(start.IsCompleted);
        Assert.Empty(_mpv.Player);

        fenster.HandleErzeugen(0x777);
        await start;

        Assert.Equal(0x777, Assert.Single(_mpv.Player).Fensterhandle);
        await StartAbwartenAsync(1);
    }

    [Fact]
    public async Task Abbruch_waehrend_des_Wartens_auf_das_Handle_erlaubt_einen_neuen_Start()
    {
        var fenster = new FensterAttrappe();
        using var abbruch = new CancellationTokenSource();

        var start = Wiedergabe.StartenAsync(fenster, abbruch.Token);
        await abbruch.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
        await Wiedergabe.StartenAsync(_fenster, Ct);
        Assert.Single(_mpv.Player);
    }

    [Fact]
    public async Task Zweiter_Start_ist_ein_Programmierfehler()
    {
        await Wiedergabe.StartenAsync(_fenster, Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Wiedergabe.StartenAsync(_fenster, Ct));
    }

    [Fact]
    public async Task Puffern_und_Weiterspielen_folgen_den_mpv_Eigenschaften()
    {
        var player = await SpielendAsync();

        player.Senden(new MpvEigenschaftGeaendert("paused-for-cache", true));
        await ZustandAbwartenAsync(WiedergabeZustand.Puffert);
        player.Senden(new MpvEigenschaftGeaendert("paused-for-cache", false));
        await ZustandAbwartenAsync(WiedergabeZustand.Spielt);
        player.Senden(new MpvEigenschaftGeaendert("core-idle", true));
        await ZustandAbwartenAsync(WiedergabeZustand.Puffert);
    }

    [Fact]
    public async Task Offline_wird_gemeldet_und_nicht_neu_versucht()
    {
        await Wiedergabe.StartenAsync(_fenster, Ct);
        (await StartAbwartenAsync(1)).Scheitern(StreamlinkFehler.Offline());

        await ZustandAbwartenAsync(WiedergabeZustand.Offline);
        Assert.Equal("Nooreax sendet gerade nicht.", Wiedergabe.Fehlermeldung);

        _zeit.Advance(TimeSpan.FromMinutes(10));
        await Wiedergabe.LeerlaufAbwartenAsync();
        Assert.Equal(WiedergabeZustand.Offline, Wiedergabe.Zustand);
        Assert.Single(_streamlink.Starts);
    }

    [Fact]
    public async Task NeuStarten_versucht_es_auch_aus_Offline_erneut()
    {
        await Wiedergabe.StartenAsync(_fenster, Ct);
        (await StartAbwartenAsync(1)).Scheitern(StreamlinkFehler.Offline());
        await ZustandAbwartenAsync(WiedergabeZustand.Offline);

        await Wiedergabe.NeuStartenAsync(Ct);

        Assert.Equal(WiedergabeZustand.Startet, Wiedergabe.Zustand);
        await StartAbwartenAsync(2);
    }

    [Fact]
    public async Task Abbruch_startet_mit_wachsendem_Abstand_neu()
    {
        var player = await SpielendAsync();
        var sitzung = _streamlink.Starts[0];

        player.Senden(new MpvDateiende(MpvEndeGrund.Eof, null));
        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);
        Assert.Equal("Der Stream ist abgebrochen. Neuer Versuch in 2 Sekunden.", Wiedergabe.Fehlermeldung);
        Assert.True(((SitzungAttrappe)await sitzung.Ergebnis.Task).Freigegeben);
        Assert.Contains("anhalten", player.Aufrufe);

        int[] abstaende = [2, 5, 10, 20, 30, 30];
        for (var i = 0; i < abstaende.Length; i++)
        {
            await KeinStartNachAsync(TimeSpan.FromSeconds(abstaende[i]) - TimeSpan.FromMilliseconds(1), i + 1);
            _zeit.Advance(TimeSpan.FromMilliseconds(1));
            var start = await StartAbwartenAsync(i + 2);
            Assert.Equal(WiedergabeZustand.Startet, Wiedergabe.Zustand);

            start.Scheitern(StreamlinkFehler.Abgebrochen("Unable to open URL"));
            await ZustandAbwartenAsync(WiedergabeZustand.Fehler);
        }

        Assert.Equal("Streamlink meldet einen Fehler: Unable to open URL. Neuer Versuch in 30 Sekunden.", Wiedergabe.Fehlermeldung);
    }

    [Fact]
    public async Task Stabile_Wiedergabe_setzt_den_Abstand_zurueck()
    {
        var player = await SpielendAsync();
        player.Senden(new MpvDateiende(MpvEndeGrund.Error, "loading failed"));
        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);
        _zeit.Advance(TimeSpan.FromSeconds(2));
        (await StartAbwartenAsync(2)).Scheitern(StreamlinkFehler.Zeitueberschreitung());
        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);
        Assert.EndsWith("Neuer Versuch in 5 Sekunden.", Wiedergabe.Fehlermeldung, StringComparison.Ordinal);

        _zeit.Advance(TimeSpan.FromSeconds(5));
        (await StartAbwartenAsync(3)).Bereitstellen(5003);
        await Warten.BisAsync(() => player.Aufrufe.Contains("laden http://127.0.0.1:5003/"), "dritter Versuch geladen");
        player.SpieltAb();
        await ZustandAbwartenAsync(WiedergabeZustand.Spielt);
        _zeit.Advance(StreamWiedergabe.StabilNach);
        player.Senden(new MpvDateiende(MpvEndeGrund.Eof, null));

        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);
        Assert.EndsWith("Neuer Versuch in 2 Sekunden.", Wiedergabe.Fehlermeldung, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ende_von_Streamlink_waehrend_der_Wiedergabe_fuehrt_zum_Neustart()
    {
        await SpielendAsync();
        var sitzung = (SitzungAttrappe)await _streamlink.Starts[0].Ergebnis.Task;

        sitzung.Beenden(new StreamlinkEnde(1, StreamlinkFehler.Abgebrochen("Read timeout")));

        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);
        Assert.StartsWith("Streamlink meldet einen Fehler: Read timeout", Wiedergabe.Fehlermeldung, StringComparison.Ordinal);
        _zeit.Advance(TimeSpan.FromSeconds(2));
        await StartAbwartenAsync(2);
    }

    [Fact]
    public async Task Regulaeres_Ende_von_Streamlink_meldet_das_Streamende()
    {
        await SpielendAsync();
        var sitzung = (SitzungAttrappe)await _streamlink.Starts[0].Ergebnis.Task;

        sitzung.Beenden(new StreamlinkEnde(0, null));

        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);
        Assert.StartsWith("Der Stream wurde beendet.", Wiedergabe.Fehlermeldung, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gestoppte_Datei_zaehlt_nicht_als_Abbruch()
    {
        var player = await SpielendAsync();

        player.Senden(new MpvDateiende(MpvEndeGrund.Stop, null));
        await Wiedergabe.LeerlaufAbwartenAsync();

        Assert.Equal(WiedergabeZustand.Spielt, Wiedergabe.Zustand);
    }

    [Fact]
    public async Task Gescheitertes_loadfile_fuehrt_zum_Neustart()
    {
        await Wiedergabe.StartenAsync(_fenster, Ct);
        (await StartAbwartenAsync(1)).Bereitstellen(5000);
        var player = _mpv.Player[0];
        await Warten.BisAsync(() => player.Aufrufe.Count > 0, "loadfile");

        player.Senden(new MpvBefehlFehlgeschlagen("loadfile", "loading failed"));

        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);
        _zeit.Advance(TimeSpan.FromSeconds(2));
        await StartAbwartenAsync(2);
    }

    [Fact]
    public async Task Fehlende_Qualitaet_ist_endgueltig_und_fragt_die_verfuegbaren_ab()
    {
        _streamlink.Qualitaeten = ["best", "1080p60", "worst"];
        await Wiedergabe.StartenAsync(_fenster, Ct);

        (await StartAbwartenAsync(1)).Scheitern(StreamlinkFehler.QualitaetNichtVerfuegbar("720p60"));

        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);
        Assert.Equal("Die Qualität „720p60“ bietet dieser Stream nicht an.", Wiedergabe.Fehlermeldung);
        await Warten.BisAsync(() => Wiedergabe.VerfuegbareQualitaeten.Count == 3, "verfügbare Qualitäten");
        _zeit.Advance(TimeSpan.FromMinutes(1));
        await Wiedergabe.LeerlaufAbwartenAsync();
        Assert.Single(_streamlink.Starts);
    }

    [Fact]
    public async Task Fehlendes_Streamlink_wird_nicht_endlos_neu_versucht()
    {
        await Wiedergabe.StartenAsync(_fenster, Ct);

        (await StartAbwartenAsync(1)).Scheitern(StreamlinkFehler.NichtGefunden("streamlink"));

        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);
        Assert.Contains("Streamlink wurde nicht gefunden", Wiedergabe.Fehlermeldung, StringComparison.Ordinal);
        _zeit.Advance(TimeSpan.FromMinutes(1));
        await Wiedergabe.LeerlaufAbwartenAsync();
        Assert.Single(_streamlink.Starts);
    }

    [Fact]
    public async Task Unerwarteter_Startfehler_wird_neu_versucht()
    {
        await Wiedergabe.StartenAsync(_fenster, Ct);

        (await StartAbwartenAsync(1)).Scheitern(new IOException("kaputt"));

        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);
        Assert.Equal("Streamlink ließ sich nicht starten. Neuer Versuch in 2 Sekunden.", Wiedergabe.Fehlermeldung);
        _zeit.Advance(TimeSpan.FromSeconds(2));
        await StartAbwartenAsync(2);
    }

    [Fact]
    public async Task Verfuegbare_Qualitaeten_kommen_nach_dem_ersten_Start()
    {
        _streamlink.Qualitaeten = ["best", "1080p60", "720p60", "audio_only", "worst"];
        var meldungen = 0;
        Wiedergabe.ZustandGeaendert += (_, _) => Interlocked.Increment(ref meldungen);

        await SpielendAsync();

        await Warten.BisAsync(() => Wiedergabe.VerfuegbareQualitaeten.Count == 5, "verfügbare Qualitäten");
        Assert.Equal(_streamlink.Qualitaeten, Wiedergabe.VerfuegbareQualitaeten);
        Assert.Equal(1, _streamlink.QualitaetenAbfragen);
        Assert.True(Volatile.Read(ref meldungen) >= 3);
    }

    [Fact]
    public async Task Qualitaetswechsel_startet_Streamlink_mit_der_neuen_Qualitaet_neu()
    {
        var player = await SpielendAsync();
        var alteSitzung = (SitzungAttrappe)await _streamlink.Starts[0].Ergebnis.Task;

        await Wiedergabe.QualitaetSetzenAsync("480p30", Ct);

        Assert.Equal("480p30", Wiedergabe.Qualitaet);
        Assert.True(alteSitzung.Freigegeben);
        Assert.Contains("anhalten", player.Aufrufe);
        Assert.Equal(WiedergabeZustand.Startet, Wiedergabe.Zustand);
        var neu = await StartAbwartenAsync(2);
        Assert.Equal("480p30", neu.Auftrag.Qualitaet);
        Assert.Single(_mpv.Player);
    }

    [Theory]
    [InlineData("")]
    [InlineData("720p 60")]
    [InlineData("best;rm")]
    [InlineData("--player-verbose")]
    public async Task Ungueltige_Qualitaet_wird_abgelehnt(string qualitaet)
    {
        await Assert.ThrowsAnyAsync<ArgumentException>(() => Wiedergabe.QualitaetSetzenAsync(qualitaet, Ct));

        Assert.Equal("720p60", Wiedergabe.Qualitaet);
    }

    [Fact]
    public async Task Ungueltige_Qualitaet_in_den_Einstellungen_wird_best()
    {
        _einstellungen.Aktuell.Returns(new Einstellungen { Qualitaet = "720p 60" });

        await using var wiedergabe = new StreamWiedergabe(Nooreax, _streamlink, _mpv, _einstellungen, NullLogger.Instance, _zeit);

        Assert.Equal("best", wiedergabe.Qualitaet);
    }

    [Fact]
    public async Task Veraltete_Sitzung_nach_einem_Neustart_wird_verworfen()
    {
        await Wiedergabe.StartenAsync(_fenster, Ct);
        var erster = await StartAbwartenAsync(1);

        await Wiedergabe.NeuStartenAsync(Ct);
        await StartAbwartenAsync(2);
        Assert.True(erster.Abbruch.IsCancellationRequested);
        var veraltet = erster.Bereitstellen(5000);

        await Warten.BisAsync(() => veraltet.Freigegeben, "veraltete Sitzung freigegeben");
        Assert.DoesNotContain("laden http://127.0.0.1:5000/", _mpv.Player[0].Aufrufe);
    }

    [Fact]
    public async Task Lautstaerke_und_Stumm_gehen_beschnitten_an_mpv()
    {
        await Wiedergabe.StartenAsync(_fenster, Ct);
        var player = _mpv.Player[0];

        Wiedergabe.Lautstaerke = 150;
        Wiedergabe.Stumm = true;
        await Wiedergabe.LeerlaufAbwartenAsync();

        Assert.Equal(100, Wiedergabe.Lautstaerke);
        Assert.True(Wiedergabe.Stumm);
        Assert.Contains("lautstaerke 100", player.Aufrufe);
        Assert.Contains("stumm True", player.Aufrufe);

        Wiedergabe.Lautstaerke = -3;
        await Wiedergabe.LeerlaufAbwartenAsync();
        Assert.Equal("lautstaerke 0", player.Aufrufe.Last(a => a.StartsWith("lautstaerke", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Ton_vor_dem_Start_geht_in_die_mpv_Startwerte()
    {
        Wiedergabe.Lautstaerke = 15;
        Wiedergabe.Stumm = true;

        await Wiedergabe.StartenAsync(_fenster, Ct);

        Assert.Equal(new MpvStart(true, 15, true), _mpv.Player[0].Start);
    }

    [Fact]
    public async Task Sichtbar_ist_anfangs_an_und_geht_in_die_mpv_Startwerte()
    {
        Assert.True(Wiedergabe.Sichtbar);

        await Wiedergabe.StartenAsync(_fenster, Ct);

        Assert.True(_mpv.Player[0].Start.Sichtbar);
    }

    [Fact]
    public async Task Unsichtbar_vor_dem_Start_startet_mpv_ohne_Video()
    {
        Wiedergabe.Sichtbar = false;

        await Wiedergabe.StartenAsync(_fenster, Ct);

        Assert.False(Wiedergabe.Sichtbar);
        Assert.False(_mpv.Player[0].Start.Sichtbar);
        Assert.DoesNotContain(_mpv.Player[0].Aufrufe, a => a.StartsWith("video", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Sichtbarkeit_schaltet_nur_das_Video_und_laesst_Ton_und_Stream_laufen()
    {
        var player = await SpielendAsync();

        Wiedergabe.Sichtbar = false;
        await Wiedergabe.LeerlaufAbwartenAsync();
        Wiedergabe.Sichtbar = false;
        Wiedergabe.Sichtbar = true;
        await Wiedergabe.LeerlaufAbwartenAsync();

        Assert.Equal(["video False", "video True"], player.Aufrufe.Where(a => a.StartsWith("video", StringComparison.Ordinal)));
        Assert.DoesNotContain("anhalten", player.Aufrufe);
        Assert.Single(_streamlink.Starts);
        Assert.Equal(WiedergabeZustand.Spielt, Wiedergabe.Zustand);
    }

    [Fact]
    public async Task Neuer_Player_nach_einem_Absturz_uebernimmt_die_Sichtbarkeit()
    {
        var alt = await SpielendAsync();
        Wiedergabe.Sichtbar = false;
        alt.Senden(new MpvBeendet());
        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);

        _zeit.Advance(TimeSpan.FromSeconds(2));
        await StartAbwartenAsync(2);

        Assert.False(_mpv.Player[1].Start.Sichtbar);
    }

    [Fact]
    public async Task Sichtbarkeit_ist_von_vielen_Threads_zugleich_setzbar()
    {
        var player = await SpielendAsync();

        await Task.WhenAll(Enumerable.Range(0, 50).Select(i => Task.Run(() => Wiedergabe.Sichtbar = i % 2 == 0, Ct)));
        Wiedergabe.Sichtbar = true;
        await Wiedergabe.LeerlaufAbwartenAsync();

        Assert.True(Wiedergabe.Sichtbar);
        Assert.Equal("video True", player.Aufrufe.Last(a => a.StartsWith("video", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Klicks_aus_mpv_gehen_ans_Fenster()
    {
        await Wiedergabe.StartenAsync(_fenster, Ct);
        var player = _mpv.Player[0];

        player.Senden(new MpvKlick(Doppelt: false));
        player.Senden(new MpvKlick(Doppelt: true));
        player.Senden(new MpvKlick(Doppelt: false));

        Assert.Equal(2, _fenster.Klicks);
        Assert.Equal(1, _fenster.Doppelklicks);
    }

    [Fact]
    public async Task Fehlende_libmpv_ist_endgueltig()
    {
        _mpv.Fehler = new DllNotFoundException("libmpv-2.dll");

        await Wiedergabe.StartenAsync(_fenster, Ct);

        Assert.Equal(WiedergabeZustand.Fehler, Wiedergabe.Zustand);
        Assert.Contains("Get-Libmpv.ps1", Wiedergabe.Fehlermeldung, StringComparison.Ordinal);
        _zeit.Advance(TimeSpan.FromMinutes(1));
        await Wiedergabe.LeerlaufAbwartenAsync();
        Assert.Empty(_streamlink.Starts);
    }

    [Fact]
    public async Task Scheiternde_mpv_Initialisierung_wird_neu_versucht()
    {
        _mpv.Fehler = new MpvFehler("mpv_initialize fehlgeschlagen", -15);

        await Wiedergabe.StartenAsync(_fenster, Ct);

        Assert.Equal(WiedergabeZustand.Fehler, Wiedergabe.Zustand);
        _mpv.Fehler = null;
        _zeit.Advance(TimeSpan.FromSeconds(2));
        await StartAbwartenAsync(1);
        Assert.Single(_mpv.Player);
    }

    [Fact]
    public async Task Abgestuerztes_mpv_wird_neu_aufgebaut()
    {
        var alt = await SpielendAsync();

        alt.Senden(new MpvBeendet());

        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);
        Assert.True(alt.Freigegeben);
        _zeit.Advance(TimeSpan.FromSeconds(2));
        await StartAbwartenAsync(2);
        Assert.Equal(2, _mpv.Player.Count);
        Assert.Equal(Handle, _mpv.Player[1].Fensterhandle);
    }

    [Fact]
    public async Task Signale_eines_ersetzten_Players_zaehlen_nicht()
    {
        var alt = await SpielendAsync();
        alt.Senden(new MpvBeendet());
        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);

        alt.Senden(new MpvDateiende(MpvEndeGrund.Eof, null));
        alt.SpieltAb();
        await Wiedergabe.LeerlaufAbwartenAsync();

        Assert.Equal(WiedergabeZustand.Fehler, Wiedergabe.Zustand);
    }

    [Fact]
    public async Task Freigabe_beendet_Streamlink_und_mpv_und_verhindert_Neustarts()
    {
        var player = await SpielendAsync();
        var sitzung = (SitzungAttrappe)await _streamlink.Starts[0].Ergebnis.Task;
        player.Senden(new MpvDateiende(MpvEndeGrund.Eof, null));
        await ZustandAbwartenAsync(WiedergabeZustand.Fehler);
        var zustaende = new List<WiedergabeZustand>();
        Wiedergabe.ZustandGeaendert += (s, _) => zustaende.Add(((IStreamWiedergabe)s!).Zustand);

        await Wiedergabe.DisposeAsync();

        Assert.Equal(WiedergabeZustand.Beendet, Wiedergabe.Zustand);
        Assert.Equal([WiedergabeZustand.Beendet], zustaende);
        Assert.True(player.Freigegeben);
        Assert.True(sitzung.Freigegeben);
        _zeit.Advance(TimeSpan.FromMinutes(5));
        Assert.Single(_streamlink.Starts);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => Wiedergabe.NeuStartenAsync(Ct));
        await Wiedergabe.DisposeAsync();
    }

    [Fact]
    public async Task Freigabe_ist_mehrfach_und_von_anderen_Threads_moeglich()
    {
        var player = await SpielendAsync();

        await Wiedergabe.DisposeAsync();
        await Task.Run(async () => await Wiedergabe.DisposeAsync(), Ct);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () => await Wiedergabe.DisposeAsync(), Ct)));
        await Wiedergabe.DisposeAsync();

        Assert.Equal(WiedergabeZustand.Beendet, Wiedergabe.Zustand);
        Assert.True(player.Freigegeben);
        Assert.Single(_mpv.Player);
    }

    [Fact]
    public async Task Gleichzeitige_erste_Freigaben_geben_genau_einmal_frei()
    {
        await SpielendAsync();
        var meldungen = 0;
        Wiedergabe.ZustandGeaendert += (_, _) => Interlocked.Increment(ref meldungen);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () => await Wiedergabe.DisposeAsync(), Ct)));

        Assert.Equal(WiedergabeZustand.Beendet, Wiedergabe.Zustand);
        Assert.Equal(1, Volatile.Read(ref meldungen));
    }

    [Fact]
    public async Task Freigabe_waehrend_des_Starts_bricht_ihn_ab_und_verwirft_die_Sitzung()
    {
        await Wiedergabe.StartenAsync(_fenster, Ct);
        var start = await StartAbwartenAsync(1);

        await Wiedergabe.DisposeAsync();

        Assert.True(start.Abbruch.IsCancellationRequested);
        var spaet = start.Bereitstellen(5000);
        await Warten.BisAsync(() => spaet.Freigegeben, "verspätete Sitzung freigegeben");
        Assert.True(_mpv.Player[0].Freigegeben);
    }

    [Fact]
    public async Task Fehlerhafter_Empfaenger_bringt_die_Steuerung_nicht_aus_dem_Tritt()
    {
        Wiedergabe.ZustandGeaendert += (_, _) => throw new InvalidOperationException("Test");

        var player = await SpielendAsync();

        Assert.Equal(WiedergabeZustand.Spielt, Wiedergabe.Zustand);
        player.Senden(new MpvEigenschaftGeaendert("paused-for-cache", true));
        await ZustandAbwartenAsync(WiedergabeZustand.Puffert);
    }

    private async Task<PlayerAttrappe> SpielendAsync()
    {
        await Wiedergabe.StartenAsync(_fenster, Ct);
        (await StartAbwartenAsync(1)).Bereitstellen(5000);
        var player = _mpv.Player[0];
        await Warten.BisAsync(() => player.Aufrufe.Contains("laden http://127.0.0.1:5000/"), "mpv lädt die Streamlink-Adresse");
        player.SpieltAb();
        await ZustandAbwartenAsync(WiedergabeZustand.Spielt);
        return player;
    }

    private async Task<StreamlinkAttrappe.Start> StartAbwartenAsync(int anzahl)
    {
        await Warten.BisAsync(() => _streamlink.Starts.Count >= anzahl, $"{anzahl}. Streamlink-Start");
        Assert.Equal(anzahl, _streamlink.Starts.Count);
        return _streamlink.Starts[anzahl - 1];
    }

    private Task ZustandAbwartenAsync(WiedergabeZustand zustand) =>
        Warten.BisAsync(() => Wiedergabe.Zustand == zustand, $"Zustand {zustand}");

    /// <summary>Lässt Zeit vergehen und prüft, dass kein weiterer Streamlink-Start folgt.</summary>
    private async Task KeinStartNachAsync(TimeSpan dauer, int bisherigeStarts)
    {
        _zeit.Advance(dauer);
        await Wiedergabe.LeerlaufAbwartenAsync();
        Assert.Equal(WiedergabeZustand.Fehler, Wiedergabe.Zustand);
        Assert.Equal(bisherigeStarts, _streamlink.Starts.Count);
    }
}
