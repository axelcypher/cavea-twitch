using System.Collections.Concurrent;
using Cavea.App.Infrastruktur;
using Cavea.Core.Chat;

namespace Cavea.App.Chat;

/// <summary>
/// Sammelt Chat-Ereignisse vom Hintergrund-Thread und gibt sie gebündelt auf dem UI-Thread weiter, höchstens
/// alle <see cref="Intervall"/>. So blockieren volle Chats die Oberfläche nicht; ohne Ereignisse läuft kein Zeitgeber.
/// </summary>
public sealed class ChatEreignisBuendler : IDisposable
{
    /// <summary>Abstand, in dem gesammelte Ereignisse weitergegeben werden.</summary>
    public static readonly TimeSpan Intervall = TimeSpan.FromMilliseconds(75);

    private readonly TimeProvider _zeit;
    private readonly IUiThread _ui;
    private readonly Action<IReadOnlyList<ChatEreignis>> _verarbeiten;
    private readonly ConcurrentQueue<ChatEreignis> _warteschlange = new();
    private readonly Lock _timerSperre = new();
    private ITimer? _timer;
    private int _geplant;
    private volatile bool _entsorgt;

    /// <param name="zeit">Zeitquelle für den Bündelungszeitgeber.</param>
    /// <param name="ui">Wechsel auf den UI-Thread.</param>
    /// <param name="verarbeiten">Bekommt jedes Bündel in Eingangsreihenfolge, auf dem UI-Thread.</param>
    public ChatEreignisBuendler(TimeProvider zeit, IUiThread ui, Action<IReadOnlyList<ChatEreignis>> verarbeiten)
    {
        _zeit = zeit;
        _ui = ui;
        _verarbeiten = verarbeiten;
    }

    /// <summary>Nimmt ein Ereignis an; threadsicher.</summary>
    public void Hinzufuegen(ChatEreignis ereignis)
    {
        if (_entsorgt)
            return;

        _warteschlange.Enqueue(ereignis);
        if (Interlocked.CompareExchange(ref _geplant, 1, 0) == 0)
            Planen();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _entsorgt = true;
        lock (_timerSperre)
        {
            _timer?.Dispose();
            _timer = null;
        }

        _warteschlange.Clear();
    }

    /// <summary>Gibt alles Gesammelte sofort weiter (UI-Thread).</summary>
    internal void Abarbeiten()
    {
        // Erst freigeben, dann leeren: Was danach eintrifft, plant ein neues Bündel.
        Volatile.Write(ref _geplant, 0);
        if (_entsorgt)
            return;

        var buendel = new List<ChatEreignis>();
        while (_warteschlange.TryDequeue(out var ereignis))
            buendel.Add(ereignis);

        if (buendel.Count > 0)
            _verarbeiten(buendel);
    }

    private void Planen()
    {
        lock (_timerSperre)
        {
            if (_entsorgt)
                return;
            _timer ??= _zeit.CreateTimer(_ => _ui.Einreihen(Abarbeiten), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _timer.Change(Intervall, Timeout.InfiniteTimeSpan);
        }
    }
}
