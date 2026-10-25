using Cavea.App.Chat;
using Cavea.App.Tests.Hilfen;
using Cavea.Core.Chat;
using Microsoft.Extensions.Time.Testing;

namespace Cavea.App.Tests.Chat;

public sealed class ChatEreignisBuendlerTests : IDisposable
{
    private readonly FakeTimeProvider _zeit = new();
    private readonly SofortUiThread _ui = new();
    private readonly List<IReadOnlyList<ChatEreignis>> _buendel = [];
    private readonly ChatEreignisBuendler _buendler;

    public ChatEreignisBuendlerTests() => _buendler = new ChatEreignisBuendler(_zeit, _ui, _buendel.Add);

    public void Dispose() => _buendler.Dispose();

    [Fact]
    public void Ereignisse_werden_erst_nach_dem_Intervall_als_ein_Buendel_weitergegeben()
    {
        _buendler.Hinzufuegen(Nachricht("a"));
        _buendler.Hinzufuegen(Nachricht("b"));
        _buendler.Hinzufuegen(Nachricht("c"));

        _zeit.Advance(ChatEreignisBuendler.Intervall - TimeSpan.FromMilliseconds(1));
        Assert.Empty(_buendel);

        _zeit.Advance(TimeSpan.FromMilliseconds(1));
        var buendel = Assert.Single(_buendel);
        Assert.Equal(["a", "b", "c"], buendel.Cast<ChatNachricht>().Select(n => n.Id));
    }

    [Fact]
    public void Spaetere_Ereignisse_bilden_ein_neues_Buendel()
    {
        _buendler.Hinzufuegen(Nachricht("a"));
        _zeit.Advance(ChatEreignisBuendler.Intervall);

        _buendler.Hinzufuegen(Nachricht("b"));
        _zeit.Advance(ChatEreignisBuendler.Intervall);

        Assert.Equal(2, _buendel.Count);
        Assert.Equal("b", ((ChatNachricht)Assert.Single(_buendel[1])).Id);
    }

    [Fact]
    public void Ohne_Ereignisse_laeuft_kein_Zeitgeber()
    {
        _zeit.Advance(TimeSpan.FromSeconds(10));

        Assert.Empty(_buendel);
    }

    [Fact]
    public void Ereignisse_aus_vielen_Threads_gehen_nicht_verloren()
    {
        Parallel.For(0, 1000, i => _buendler.Hinzufuegen(Nachricht($"n{i}")));

        _zeit.Advance(ChatEreignisBuendler.Intervall);

        Assert.Equal(1000, _buendel.Sum(b => b.Count));
    }

    [Fact]
    public void Nach_dem_Freigeben_wird_nichts_mehr_weitergegeben()
    {
        _buendler.Hinzufuegen(Nachricht("a"));

        _buendler.Dispose();
        _zeit.Advance(ChatEreignisBuendler.Intervall);
        _buendler.Hinzufuegen(Nachricht("b"));
        _zeit.Advance(ChatEreignisBuendler.Intervall);

        Assert.Empty(_buendel);
    }

    [Fact]
    public void Abarbeiten_laeuft_ueber_den_UI_Thread_mit_niedriger_Prioritaet()
    {
        _ui.EinreihenZurueckhalten = true;
        _buendler.Hinzufuegen(Nachricht("a"));

        _zeit.Advance(ChatEreignisBuendler.Intervall);
        Assert.Empty(_buendel);
        Assert.Equal(1, _ui.AnzahlEingereiht);

        _ui.AllesAbarbeiten();
        Assert.Single(_buendel);
    }

    private static ChatNachricht Nachricht(string id) => Chatdaten.Nachricht("1", id, id);
}
