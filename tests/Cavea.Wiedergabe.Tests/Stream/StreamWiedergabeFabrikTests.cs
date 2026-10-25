using Cavea.Core.Einstellungen;
using Cavea.Core.Kanaele;
using Cavea.Wiedergabe.Stream;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Stream;

public sealed class StreamWiedergabeFabrikTests
{
    private readonly IEinstellungen _einstellungen = Substitute.For<IEinstellungen>();
    private string? _libmpvProblem;
    private string? _gesuchterPfad;
    private bool _streamlinkVorhanden = true;

    public StreamWiedergabeFabrikTests() =>
        _einstellungen.Aktuell.Returns(new Einstellungen { StreamlinkPfad = @"D:\sl\streamlink.exe" });

    [Fact]
    public void Bereit_wenn_libmpv_und_Streamlink_da_sind()
    {
        Assert.True(Fabrik().IstBereit(out var problem));

        Assert.Null(problem);
        Assert.Equal(@"D:\sl\streamlink.exe", _gesuchterPfad);
    }

    [Fact]
    public void Fehlende_libmpv_wird_erklaert()
    {
        _libmpvProblem = "libmpv fehlt";

        Assert.False(Fabrik().IstBereit(out var problem));

        Assert.Equal("libmpv fehlt", problem);
    }

    [Fact]
    public void Fehlendes_Streamlink_wird_mit_dem_eingestellten_Pfad_erklaert()
    {
        _streamlinkVorhanden = false;

        Assert.False(Fabrik().IstBereit(out var problem));

        Assert.Contains(@"Streamlink wurde nicht gefunden („D:\sl\streamlink.exe“)", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Beide_Probleme_stehen_untereinander()
    {
        _libmpvProblem = "libmpv fehlt";
        _streamlinkVorhanden = false;

        Assert.False(Fabrik().IstBereit(out var problem));

        var zeilen = problem!.Split(Environment.NewLine);
        Assert.Equal(2, zeilen.Length);
        Assert.Equal("libmpv fehlt", zeilen[0]);
    }

    [Fact]
    public async Task Erzeugt_eine_wartende_Wiedergabe_fuer_den_Kanal()
    {
        var kanal = new Kanal("1", "nooreax", "Nooreax");

        await using var wiedergabe = Fabrik().Erzeugen(kanal);

        Assert.Same(kanal, wiedergabe.Kanal);
        Assert.Equal(WiedergabeZustand.Wartet, wiedergabe.Zustand);
    }

    [Fact]
    public void Ungueltiger_Login_wird_abgelehnt()
    {
        Assert.Throws<ArgumentException>(() => Fabrik().Erzeugen(new Kanal("1", "kein login", "X")));
    }

    private StreamWiedergabeFabrik Fabrik() =>
        new(
            _einstellungen,
            new StreamlinkAttrappe(),
            new MpvAttrappe(),
            NullLoggerFactory.Instance,
            new FakeTimeProvider(),
            () => _libmpvProblem,
            pfad =>
            {
                _gesuchterPfad = pfad;
                return _streamlinkVorhanden ? pfad : null;
            });
}
