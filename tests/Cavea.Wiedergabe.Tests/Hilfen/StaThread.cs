using System.Runtime.ExceptionServices;
using System.Windows.Threading;

namespace Cavea.Wiedergabe.Tests.Hilfen;

/// <summary>Führt Code auf einem eigenen STA-Thread mit laufendem WPF-Dispatcher aus, wie auf einem UI-Thread.</summary>
internal static class StaThread
{
    public static void Ausfuehren(Func<Task> aktion, TimeSpan frist)
    {
        Exception? fehler = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await aktion();
                }
                catch (Exception e)
                {
                    fehler = e;
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "Test-UI-Thread",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        if (!thread.Join(frist))
            throw new TimeoutException($"Der UI-Thread des Tests lief länger als {frist}.");
        if (fehler is not null)
            ExceptionDispatchInfo.Capture(fehler).Throw();
    }

    /// <summary>Lässt den Dispatcher alles abarbeiten, was mindestens Hintergrund-Priorität hat.</summary>
    public static async Task DispatcherLeerenAsync() =>
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
}
