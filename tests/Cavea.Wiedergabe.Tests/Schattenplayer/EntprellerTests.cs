using Cavea.Wiedergabe.Schattenplayer;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Schattenplayer;

public sealed class EntprellerTests : IDisposable
{
    private readonly FakeTimeProvider _zeit = new();
    private readonly Entpreller _entpreller;
    private int _ausgeloest;

    public EntprellerTests() =>
        _entpreller = new Entpreller(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10), _zeit, () => _ausgeloest++);

    public void Dispose() => _entpreller.Dispose();

    [Fact]
    public void Loest_nach_der_Ruhezeit_einmal_aus()
    {
        _entpreller.Anstossen();
        _zeit.Advance(TimeSpan.FromMilliseconds(2999));
        Assert.Equal(0, _ausgeloest);

        _zeit.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, _ausgeloest);

        _zeit.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, _ausgeloest);
    }

    [Fact]
    public void Jeder_Anstoss_verlaengert_die_Ruhezeit()
    {
        _entpreller.Anstossen();
        _zeit.Advance(TimeSpan.FromSeconds(2));
        _entpreller.Anstossen();
        _zeit.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(0, _ausgeloest);
        _zeit.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, _ausgeloest);
    }

    [Fact]
    public void Spaetestens_nach_der_Hoechstwartezeit()
    {
        for (var i = 0; i < 5; i++)
        {
            _entpreller.Anstossen();
            _zeit.Advance(TimeSpan.FromSeconds(2));
        }

        Assert.Equal(1, _ausgeloest);
        Assert.Equal(TimeSpan.FromSeconds(10), _zeit.GetUtcNow() - _zeit.Start);
    }

    [Fact]
    public void Abbrechen_verwirft_den_offenen_Anstoss()
    {
        _entpreller.Anstossen();

        _entpreller.Abbrechen();
        _zeit.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(0, _ausgeloest);
    }

    [Fact]
    public void Nach_der_Freigabe_passiert_nichts_mehr()
    {
        _entpreller.Anstossen();

        _entpreller.Dispose();
        _entpreller.Anstossen();
        _zeit.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(0, _ausgeloest);
    }
}
