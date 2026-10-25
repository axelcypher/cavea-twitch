using System.Windows;

namespace Cavea.Prototyp.Schattenplayer;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Optionen optionen;
        try
        {
            optionen = Optionen.Parse(args);
        }
        catch (Exception e) when (e is ArgumentException or FormatException)
        {
            Console.Error.WriteLine(e.Message);
            Console.Error.WriteLine(Optionen.Hilfe);
            return 2;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            var exitCode = 0;
            try
            {
                exitCode = optionen.Login ? await Laeufe.LoginAsync() : await Laeufe.MessenAsync(optionen);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                exitCode = 1;
            }
            finally
            {
                app.Shutdown(exitCode);
            }
        };
        return app.Run();
    }
}
