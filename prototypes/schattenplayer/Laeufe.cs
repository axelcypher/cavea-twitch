using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace Cavea.Prototyp.Schattenplayer;

internal static class Laeufe
{
    private static readonly TimeSpan Takt = TimeSpan.FromSeconds(15);

    // Schalten die Chromium-Sparmaßnahmen für Hintergrund-Tabs, verdeckte Fenster und Hintergrundvideos ab.
    private static readonly string[] Drosselungsflags =
    [
        "--disable-background-timer-throttling",
        "--disable-renderer-backgrounding",
        "--disable-backgrounding-occluded-windows",
        "--disable-features=CalculateNativeWinOcclusion,IntensiveWakeUpThrottling,BackgroundVideoTrackOptimization,BackgroundVideoPauseOptimization",
    ];

    /// <summary>Öffnet die Twitch-Anmeldung im gemeinsamen Profil; anmelden muss sich der Nutzer selbst.</summary>
    public static async Task<int> LoginAsync()
    {
        var umgebung = await UmgebungAsync(mitFlags: false);
        var fenster = new Window { Title = "Cavea-Prototyp – bei Twitch anmelden, danach dieses Fenster schließen", Width = 1000, Height = 800 };
        var geschlossen = new TaskCompletionSource();
        fenster.Closed += (_, _) => geschlossen.TrySetResult();
        fenster.Show();

        var controller = await umgebung.CreateCoreWebView2ControllerAsync(new WindowInteropHelper(fenster).Handle);
        Fensterflaeche.Binden(fenster, controller);
        controller.CoreWebView2.Navigate("https://www.twitch.tv/login");
        Console.WriteLine($"Profil: {Optionen.ProfilOrdner}");
        Console.WriteLine("Im Fenster bei Twitch anmelden und es danach schließen.");

        await geschlossen.Task;
        controller.Close();
        return 0;
    }

    public static async Task<int> MessenAsync(Optionen optionen)
    {
        Directory.CreateDirectory(optionen.ErgebnisOrdner);
        var lauf = $"{DateTime.Now:yyyyMMdd-HHmmss}_{optionen.Kuerzel}";
        var basis = Path.Combine(optionen.ErgebnisOrdner, lauf);
        using var protokoll = new Protokoll(basis + ".log");

        var umgebung = await UmgebungAsync(optionen.Flags);
        protokoll.Schreiben($"Lauf {lauf}: {string.Join(", ", optionen.Kanaele)}, {optionen.Minuten} min, WebView2 {umgebung.BrowserVersionString}");

        var abbruch = new TaskCompletionSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            abbruch.TrySetResult();
        };

        var player = new List<Schattenplayer>();
        for (var i = 0; i < optionen.Kanaele.Count; i++)
        {
            var kanal = optionen.Kanaele[i];
            var p = await Schattenplayer.StartenAsync(umgebung, kanal, optionen, i, protokoll, $"{basis}_{kanal}_minute-watched.json");
            p.FensterGeschlossen += (_, _) => abbruch.TrySetResult();
            player.Add(p);
        }

        var ram = new List<double>();
        var start = DateTime.Now;
        var ende = start + TimeSpan.FromMinutes(optionen.Minuten);
        await using (var csv = new StreamWriter(basis + ".csv"))
        {
            await csv.WriteLineAsync(Messung.CsvKopf);
            while (DateTime.Now < ende)
            {
                await Task.WhenAny(Task.Delay(Takt), abbruch.Task);
                if (abbruch.Task.IsCompleted)
                {
                    protokoll.Schreiben("Abgebrochen.");
                    break;
                }

                var (arbeit, privat) = Speicher.Messen(umgebung);
                ram.Add(arbeit);
                foreach (var p in player)
                {
                    var vorher = p.Messungen.LastOrDefault();
                    var messung = await p.MessenAsync();
                    var anzahl = p.Tracking.Ereignisse.Count;
                    await csv.WriteLineAsync(messung.AlsCsv(p.Kanal, vorher, anzahl, arbeit, privat));
                    protokoll.Schreiben(messung.AlsZeile(p.Kanal, vorher, anzahl, arbeit));
                }

                await csv.FlushAsync();
            }
        }

        var dauer = DateTime.Now - start;
        foreach (var p in player)
        {
            var bericht = Bericht.Erstellen(lauf, optionen, p, dauer, ram);
            protokoll.Schreiben(Environment.NewLine + bericht.AlsText());
            bericht.AnZusammenfassungAnhaengen(Path.Combine(optionen.ErgebnisOrdner, "zusammenfassung.csv"));
            await p.BildSpeichernAsync($"{basis}_{p.Kanal}.png");
            p.Beenden();
        }

        return 0;
    }

    private static Task<CoreWebView2Environment> UmgebungAsync(bool mitFlags)
    {
        Directory.CreateDirectory(Optionen.ProfilOrdner);
        // Ohne Nutzergeste würde Chromium den nicht stummgeschalteten Player blockieren.
        var argumente = new List<string> { "--autoplay-policy=no-user-gesture-required" };
        if (mitFlags) argumente.AddRange(Drosselungsflags);
        return CoreWebView2Environment.CreateAsync(
            null, Optionen.ProfilOrdner, new CoreWebView2EnvironmentOptions(additionalBrowserArguments: string.Join(' ', argumente)));
    }
}
