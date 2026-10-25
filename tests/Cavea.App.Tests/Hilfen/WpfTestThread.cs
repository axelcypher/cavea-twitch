using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace Cavea.App.Tests.Hilfen;

/// <summary>
/// Ein gemeinsamer STA-Thread mit laufendem Dispatcher und der App samt Ressourcen (Farben, Stile), damit
/// WPF-Objekte und Ansichten in Tests wie in der App entstehen.
/// </summary>
internal static class WpfTestThread
{
    private static readonly Lazy<Dispatcher> Verteiler = new(Starten, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Alle Bindungsfehler, die WPF seit dem Start gemeldet hat (z. B. falsch geschriebene Pfade).</summary>
    public static ConcurrentQueue<string> Bindungsfehler { get; } = new();

    public static void Ausfuehren(Action aktion) => Verteiler.Value.Invoke(aktion);

    public static T Ausfuehren<T>(Func<T> funktion) => Verteiler.Value.Invoke(funktion);

    public static Task AusfuehrenAsync(Func<Task> funktion) => Verteiler.Value.InvokeAsync(funktion).Task.Unwrap();

    /// <summary>Lässt den Dispatcher alles bis einschließlich der angegebenen Priorität abarbeiten.</summary>
    public static void Abarbeiten(DispatcherPriority bis = DispatcherPriority.Background) =>
        Verteiler.Value.Invoke(() => { }, bis);

    private sealed class Sammler : TraceListener
    {
        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrEmpty(message))
                Bindungsfehler.Enqueue(message);
        }
    }

    private static Dispatcher Starten()
    {
        Dispatcher? verteiler = null;
        Exception? fehler = null;
        using var bereit = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            try
            {
                verteiler = Dispatcher.CurrentDispatcher;
                PresentationTraceSources.Refresh();
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
                PresentationTraceSources.DataBindingSource.Listeners.Add(new Sammler());
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.InitializeComponent();
            }
            catch (Exception ex)
            {
                fehler = ex;
            }
            finally
            {
                bereit.Set();
            }

            if (fehler is null)
                Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "WPF-Testthread",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        bereit.Wait();
        if (fehler is not null)
            throw new InvalidOperationException("Der WPF-Testthread ließ sich nicht starten.", fehler);
        return verteiler!;
    }
}

/// <summary>
/// Alle Tests auf dem gemeinsamen WPF-Testthread laufen nacheinander. Parallel würden sich ihre verschachtelten
/// Dispatcher-Schleifen (Layout abwarten, eingereihte Aufgaben abarbeiten) gegenseitig unterbrechen und blockieren.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WpfSammlung
{
    /// <summary>Name der Sammlung für <c>[Collection]</c>.</summary>
    public const string Name = "WPF-Testthread";
}
