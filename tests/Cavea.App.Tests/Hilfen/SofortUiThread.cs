using Cavea.App.Infrastruktur;

namespace Cavea.App.Tests.Hilfen;

/// <summary>UI-Thread für Tests: führt alles sofort aus; Eingereihtes optional erst auf Anforderung.</summary>
internal sealed class SofortUiThread : IUiThread
{
    private readonly Queue<Action> _eingereiht = new();

    /// <summary>Wenn true, wartet <see cref="Einreihen"/> bis <see cref="AllesAbarbeiten"/>.</summary>
    public bool EinreihenZurueckhalten { get; set; }

    public bool IstUiThread => true;

    public int AnzahlEingereiht => _eingereiht.Count;

    public void Ausfuehren(Action aktion) => aktion();

    public void Einreihen(Action aktion)
    {
        if (EinreihenZurueckhalten)
            _eingereiht.Enqueue(aktion);
        else
            aktion();
    }

    public void AllesAbarbeiten()
    {
        while (_eingereiht.TryDequeue(out var aktion))
            aktion();
    }
}
