using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace Cavea.App.Tests.Hilfen;

/// <summary>
/// Ein gemeinsamer STA-Thread mit laufendem Dispatcher und einer schlichten <see cref="Application"/> mit den
/// Ressourcen der App (Farben, Stile), damit WPF-Objekte und Ansichten in Tests wie in der App entstehen.
/// </summary>
/// <remarks>
/// <para>
/// Bewusst nicht die echte <see cref="App"/>: Deren <c>OnStartup</c> liefe beim ersten Dispatcher-Durchlauf an und
/// startete Logging in den echten Log-Ordner, die globale Fehlerbehandlung (Meldungsfenster statt Testfehler), die
/// Einzelinstanz-Sperre und den Startablauf mit seinen Dialogen.
/// </para>
/// <para>
/// Unbehandelte Ausnahmen auf dem Testthread (etwa aus <c>async void</c>-Ereignissen einer Ansicht) halten den
/// Dispatcher nicht an: Sie werden protokolliert und beim nächsten Aufruf an den Test weitergereicht. Jeder Aufruf
/// hat eine Frist, damit ein blockierter Testthread als Fehler endet statt den Testlauf aufzuhängen.
/// </para>
/// </remarks>
internal static class WpfTestThread
{
    /// <summary>Ressourcen der App, wie sie <c>App.xaml</c> einbindet.</summary>
    public static readonly Uri Ressourcen = new("/Cavea;component/Themen/Stile.xaml", UriKind.Relative);

    /// <summary>App-Symbol für die Titelleisten (<c>Bild.AppSymbol</c>), das <c>App.xaml</c> daneben einbindet.</summary>
    public static readonly Uri AppSymbol = new("/Cavea;component/Themen/AppSymbol.xaml", UriKind.Relative);

    /// <summary>So lange darf ein einzelner Aufruf auf dem Testthread höchstens dauern.</summary>
    public static readonly TimeSpan Frist = TimeSpan.FromSeconds(60);

    private static readonly Lazy<Dispatcher> Verteiler = new(Starten, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly ConcurrentQueue<Exception> Unbehandelt = new();

    /// <summary>Alle Bindungsfehler, die WPF gemeldet hat (z. B. falsch geschriebene Pfade); Tests leeren sie bei Bedarf.</summary>
    public static ConcurrentQueue<string> Bindungsfehler { get; } = new();

    /// <summary>Lebenszeichen der Test-App mit Stacktrace: Beenden, Herunterfahren des Dispatchers, unbehandelte Ausnahmen.</summary>
    public static ConcurrentQueue<string> Protokoll { get; } = new();

    public static void Ausfuehren(Action aktion) => Ausfuehren<object?>(() =>
    {
        aktion();
        return null;
    });

    public static T Ausfuehren<T>(Func<T> funktion)
    {
        var verteiler = Bereit();
        if (verteiler.CheckAccess())
            return funktion();

        var aufgabe = verteiler.InvokeAsync(funktion).Task;
        Warten(aufgabe);
        var ergebnis = aufgabe.GetAwaiter().GetResult();
        UnbehandeltesMelden();
        return ergebnis;
    }

    public static async Task AusfuehrenAsync(Func<Task> funktion)
    {
        var aufgabe = Bereit().InvokeAsync(funktion).Task.Unwrap();
        if (await Task.WhenAny(aufgabe, Task.Delay(Frist)) != aufgabe)
            throw Zeitueberschreitung();
        await aufgabe;
        UnbehandeltesMelden();
    }

    /// <summary>Lässt den Dispatcher alles bis einschließlich der angegebenen Priorität abarbeiten.</summary>
    public static void Abarbeiten(DispatcherPriority bis = DispatcherPriority.Background)
    {
        var aufgabe = Bereit().InvokeAsync(() => { }, bis).Task;
        Warten(aufgabe);
        UnbehandeltesMelden();
    }

    /// <summary>Der Dispatcher des Testthreads; bricht mit klarer Meldung ab, wenn die Test-App nicht mehr läuft.</summary>
    private static Dispatcher Bereit()
    {
        var verteiler = Verteiler.Value;
        if (verteiler.HasShutdownStarted || verteiler.Thread is not { IsAlive: true } || Application.Current is null)
        {
            throw new InvalidOperationException(
                "Die WPF-Test-App läuft nicht mehr; dieser und alle folgenden WPF-Tests können nicht laufen. Protokoll:" +
                Environment.NewLine + string.Join(Environment.NewLine, Protokoll));
        }

        return verteiler;
    }

    private static void Warten(Task aufgabe)
    {
        if (!((IAsyncResult)aufgabe).AsyncWaitHandle.WaitOne(Frist))
            throw Zeitueberschreitung();
    }

    private static TimeoutException Zeitueberschreitung() =>
        new($"Der WPF-Testthread hat nicht binnen {Frist.TotalSeconds:0} s geantwortet. Protokoll:{Environment.NewLine}" +
            string.Join(Environment.NewLine, Protokoll));

    /// <summary>Reicht eine unbehandelte Ausnahme des Testthreads an den laufenden Test weiter.</summary>
    private static void UnbehandeltesMelden()
    {
        if (Unbehandelt.TryDequeue(out var fehler))
            throw new InvalidOperationException($"Unbehandelte Ausnahme auf dem WPF-Testthread: {fehler.Message}", fehler);
    }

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

                App.KulturSetzen();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(Ressourcen));
                app.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(AppSymbol));

                app.Exit += (_, e) => Protokoll.Enqueue($"Application.Exit (Code {e.ApplicationExitCode}){Environment.NewLine}{Environment.StackTrace}");
                app.DispatcherUnhandledException += (_, e) =>
                {
                    Protokoll.Enqueue($"Unbehandelte Ausnahme auf dem WPF-Testthread:{Environment.NewLine}{e.Exception}");
                    Unbehandelt.Enqueue(e.Exception);
                    e.Handled = true;
                };
                verteiler.ShutdownStarted += (_, _) => Protokoll.Enqueue($"Dispatcher.ShutdownStarted{Environment.NewLine}{Environment.StackTrace}");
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
