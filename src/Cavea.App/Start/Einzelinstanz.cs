using System.Runtime.InteropServices;
using Cavea.Core.Gemeinsam;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Start;

/// <summary>
/// Sorgt dafür, dass Cavea je Windows-Sitzung nur einmal läuft. Die erste Instanz hält einen benannten Mutex und
/// wartet auf einen Weckruf; jede weitere Instanz weckt die erste (die ihr Fenster nach vorne holt) und beendet sich.
/// </summary>
/// <remarks>
/// Der Mutex wird nur als Existenzzeichen benutzt, nicht gesperrt: So hängt nichts am erzeugenden Thread, und mit
/// dem Prozess verschwindet auch der Mutex. Namen sind für Tests einstellbar.
/// </remarks>
public sealed partial class Einzelinstanz : IDisposable
{
    /// <summary>Name des Mutex für die echte App (je Windows-Sitzung).</summary>
    public const string StandardMutexName = @"Local\Cavea.Einzelinstanz";

    /// <summary>Name des Weck-Ereignisses für die echte App.</summary>
    public const string StandardWeckName = @"Local\Cavea.Wecken";

    private const int AlleProzesse = -1;

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _weckruf;
    private readonly ILogger _logger;
    private readonly Lock _sperre = new();
    private RegisteredWaitHandle? _warten;
    private bool _entsorgt;

    /// <summary>Prüft, ob schon eine Instanz mit diesen Namen läuft.</summary>
    /// <param name="mutexName">Name des Mutex, etwa <see cref="StandardMutexName"/>.</param>
    /// <param name="weckName">Name des Weck-Ereignisses, etwa <see cref="StandardWeckName"/>.</param>
    /// <param name="logger">Protokoll, auch für Fehler in Empfängern von <see cref="Geweckt"/>.</param>
    /// <exception cref="UnauthorizedAccessException">Wenn die Objekte einer Instanz mit höheren Rechten gehören.</exception>
    /// <exception cref="WaitHandleCannotBeOpenedException">Wenn ein Name schon für ein anderes Systemobjekt vergeben ist.</exception>
    /// <remarks>Scheitert der Aufbau, ist nichts belegt: Ein schon angelegter Mutex wird wieder freigegeben.</remarks>
    public Einzelinstanz(string mutexName, string weckName, ILogger logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mutexName);
        ArgumentException.ThrowIfNullOrWhiteSpace(weckName);
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _mutex = new Mutex(initiallyOwned: false, mutexName, out var neu);
        IstErste = neu;

        try
        {
            // Automatisch zurückgesetzt: Jeder Weckruf weckt genau einmal; ein Weckruf vor dem Zuhören geht nicht verloren.
            _weckruf = new EventWaitHandle(false, EventResetMode.AutoReset, weckName);
        }
        catch
        {
            _mutex.Dispose();
            throw;
        }
    }

    /// <summary>Wird ausgelöst, wenn eine weitere Instanz gestartet wurde; kommt auf einem Pool-Thread.</summary>
    public event EventHandler? Geweckt;

    /// <summary>Ob dies die erste laufende Instanz ist.</summary>
    public bool IstErste { get; }

    /// <summary>Erste Instanz: ab jetzt auf Weckrufe weiterer Instanzen hören.</summary>
    /// <exception cref="InvalidOperationException">Wenn dies nicht die erste Instanz ist.</exception>
    public void Zuhoeren()
    {
        if (!IstErste)
            throw new InvalidOperationException("Nur die erste Instanz hört auf Weckrufe.");

        lock (_sperre)
        {
            ObjectDisposedException.ThrowIf(_entsorgt, this);
            _warten ??= ThreadPool.RegisterWaitForSingleObject(_weckruf, BeiWeckruf, null, Timeout.Infinite, executeOnlyOnce: false);
        }
    }

    /// <summary>Weitere Instanz: weckt die erste und erlaubt ihr, ihr Fenster in den Vordergrund zu holen.</summary>
    public void ErsteWecken()
    {
        lock (_sperre)
        {
            ObjectDisposedException.ThrowIf(_entsorgt, this);

            VordergrundFreigeben();
            _weckruf.Set();
        }
    }

    /// <summary>Erlaubt der ersten Instanz, ihr Fenster nach vorne zu holen (vor dem Weckruf oder der Kanal-Weitergabe).</summary>
    /// <remarks>Nur der Prozess, der gerade den Vordergrund hat (dieser hier, frisch vom Nutzer oder einem Programm wie Scry gestartet), darf ihn abgeben.</remarks>
    public static void VordergrundFreigeben() => _ = AllowSetForegroundWindow(AlleProzesse);

    /// <inheritdoc />
    public void Dispose()
    {
        RegisteredWaitHandle? warten;
        lock (_sperre)
        {
            if (_entsorgt)
                return;
            _entsorgt = true;
            warten = _warten;
            _warten = null;
        }

        // Wartet, bis ein laufender Rückruf fertig ist, damit danach kein Weckruf mehr ankommt.
        if (warten is not null)
        {
            using var fertig = new ManualResetEvent(false);
            if (warten.Unregister(fertig))
                fertig.WaitOne(TimeSpan.FromSeconds(2));
        }

        _weckruf.Dispose();
        _mutex.Dispose();
    }

    private void BeiWeckruf(object? zustand, bool zeitAbgelaufen)
    {
        bool entsorgt;
        lock (_sperre)
            entsorgt = _entsorgt;
        if (entsorgt)
            return;

        _logger.LogInformation("Eine weitere Instanz wurde gestartet; das Fenster kommt nach vorne.");
        Ereignisse.Ausloesen(Geweckt, this, _logger);
    }

    [LibraryImport("user32.dll")]
    private static partial int AllowSetForegroundWindow(int prozessId);
}
