using Cavea.App.Streams;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Kanaele;
using Cavea.Wiedergabe.Mpv;
using Cavea.Wiedergabe.Stream;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cavea.App.Tests.Streams;

public sealed class StreamViewModelTests : IDisposable
{
    private readonly IStreamUmgebung _umgebung = Substitute.For<IStreamUmgebung>();
    private readonly FakeMpvFenster _fenster = new();

    public void Dispose() => _fenster.Dispose();

    [Fact]
    public void Starten_wirkt_nur_einmal()
    {
        var wiedergabe = new FakeWiedergabe(TestKanaele.A);
        var stream = Stream(wiedergabe);

        stream.Starten();
        stream.Starten();

        Assert.Same(_fenster, Assert.Single(wiedergabe.GestartetMit));
    }

    [Fact]
    public void Startfehler_wird_verstaendlich_angezeigt()
    {
        var wiedergabe = Substitute.For<IStreamWiedergabe>();
        wiedergabe.Kanal.Returns(TestKanaele.A);
        wiedergabe.Qualitaet.Returns("best");
        wiedergabe.VerfuegbareQualitaeten.Returns([]);
        wiedergabe.StartenAsync(Arg.Any<IMpvFenster>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("libmpv-2.dll fehlt")));
        var stream = Stream(wiedergabe);

        stream.Starten();

        Assert.Equal(WiedergabeZustand.Fehler, stream.Zustand);
        Assert.Equal("Die Wiedergabe ließ sich nicht starten: libmpv-2.dll fehlt", stream.ZustandText);
        Assert.True(stream.IstGestoert);
    }

    [Fact]
    public async Task Neu_laden_startet_die_Wiedergabe_neu()
    {
        var wiedergabe = new FakeWiedergabe(TestKanaele.A);
        var stream = Stream(wiedergabe);

        await stream.NeuLadenCommand.ExecuteAsync(null);

        Assert.Equal(1, wiedergabe.AnzahlNeustarts);
    }

    [Fact]
    public void Lautstaerke_und_Ton_gehen_an_die_Wiedergabe()
    {
        var wiedergabe = new FakeWiedergabe(TestKanaele.A);
        var stream = Stream(wiedergabe);

        stream.Lautstaerke = 30;
        stream.IstHoerbar = false;

        Assert.Equal(30, wiedergabe.Lautstaerke);
        Assert.True(wiedergabe.Stumm);
        Assert.True(stream.IstTonAus);
        Assert.Equal("Stumm, weil eine andere Kachel ausgewählt ist", stream.StummBeschriftung);
    }

    [Fact]
    public void Die_aktuelle_Qualitaet_steht_immer_zur_Auswahl()
    {
        var stream = Stream(new FakeWiedergabe(TestKanaele.A));

        Assert.Equal(["best"], stream.Qualitaeten);
        Assert.Equal("best", stream.GewaehlteQualitaet);
    }

    [Fact]
    public void Lauter_und_leiser_in_Zehnerschritten_und_begrenzt()
    {
        var wiedergabe = new FakeWiedergabe(TestKanaele.A);
        var stream = Stream(wiedergabe);
        Assert.Equal("Lautstärke: 80 %", stream.LautstaerkeText);

        stream.LauterCommand.Execute(null);
        stream.LauterCommand.Execute(null);
        Assert.Equal(100, stream.Lautstaerke);
        Assert.Equal(100, wiedergabe.Lautstaerke);
        Assert.False(stream.LauterCommand.CanExecute(null));

        stream.Lautstaerke = 5;
        stream.LeiserCommand.Execute(null);
        Assert.Equal(0, stream.Lautstaerke);
        Assert.False(stream.LeiserCommand.CanExecute(null));
        Assert.Equal("Lautstärke: 0 %", stream.LautstaerkeText);
    }

    [Fact]
    public void Sichtbarkeit_geht_an_die_Wiedergabe()
    {
        var wiedergabe = new FakeWiedergabe(TestKanaele.A);
        var stream = Stream(wiedergabe);
        Assert.True(wiedergabe.Sichtbar);

        stream.IstSichtbar = false;
        Assert.False(wiedergabe.Sichtbar);

        stream.IstSichtbar = true;
        Assert.True(wiedergabe.Sichtbar);
    }

    [Fact]
    public void Offline_wird_mit_Kanalnamen_gemeldet()
    {
        var wiedergabe = new FakeWiedergabe(TestKanaele.A);
        var stream = Stream(wiedergabe);

        wiedergabe.Melden(WiedergabeZustand.Offline);

        Assert.Equal("Alpha ist gerade offline.", stream.ZustandText);
        Assert.False(stream.ZeigtBild);
        Assert.True(stream.IstGestoert);
    }

    [Fact]
    public async Task Freigeben_loest_erst_die_Ansicht_dann_die_Wiedergabe_und_zuletzt_das_Fenster()
    {
        var reihenfolge = new List<string>();
        StreamViewModel? stream = null;
        var wiedergabe = new FakeWiedergabe(TestKanaele.A)
        {
            BeimFreigeben = () =>
            {
                reihenfolge.Add(stream!.Fenster is null ? "Wiedergabe nach Ansicht" : "Wiedergabe vor Ansicht");
                reihenfolge.Add(_fenster.Entsorgt ? "Fenster zu früh" : "Fenster noch da");
            },
        };
        stream = Stream(wiedergabe);

        await stream.DisposeAsync();
        await stream.DisposeAsync();

        Assert.Equal(["Wiedergabe nach Ansicht", "Fenster noch da"], reihenfolge);
        Assert.True(_fenster.Entsorgt);
        Assert.False(_fenster.HatAbonnenten);
    }

    [Fact]
    public async Task Klicks_nach_dem_Freigeben_werden_ignoriert()
    {
        var stream = Stream(new FakeWiedergabe(TestKanaele.A));
        await stream.DisposeAsync();

        _fenster.Klicken();

        _umgebung.DidNotReceive().Auswaehlen(Arg.Any<StreamViewModel>());
    }

    private StreamViewModel Stream(IStreamWiedergabe wiedergabe) =>
        new(wiedergabe.Kanal, wiedergabe, _fenster, _umgebung, new SofortUiThread(), 80, NullLogger.Instance);
}

public sealed class SessionVorrangTests
{
    [Fact]
    public void Umschalten_heftet_an_und_wieder_ab()
    {
        var vorrang = new SessionVorrang(NullLogger<SessionVorrang>.Instance);
        var meldungen = 0;
        vorrang.Geaendert += (_, _) => meldungen++;

        vorrang.Umschalten("1");
        Assert.Equal("1", vorrang.KanalId);

        vorrang.Umschalten("2");
        Assert.Equal("2", vorrang.KanalId);

        vorrang.Umschalten("2");
        Assert.Null(vorrang.KanalId);
        Assert.Equal(3, meldungen);
    }

    [Fact]
    public void Freigeben_wirkt_nur_fuer_den_angehefteten_Kanal()
    {
        var vorrang = new SessionVorrang(NullLogger<SessionVorrang>.Instance);
        vorrang.Umschalten("1");

        vorrang.Freigeben("2");
        Assert.Equal("1", vorrang.KanalId);

        vorrang.Freigeben("1");
        Assert.Null(vorrang.KanalId);
    }
}
