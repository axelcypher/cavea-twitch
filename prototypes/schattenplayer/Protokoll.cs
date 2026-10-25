namespace Cavea.Prototyp.Schattenplayer;

/// <summary>Schreibt Zeilen mit Uhrzeit in die Konsole und in die Logdatei des Laufs.</summary>
internal sealed class Protokoll(string datei) : IDisposable
{
    private readonly StreamWriter _schreiber = new(datei, append: true) { AutoFlush = true };

    public void Schreiben(string zeile)
    {
        var mitZeit = $"{DateTime.Now:HH:mm:ss} {zeile}";
        Console.WriteLine(mitZeit);
        _schreiber.WriteLine(mitZeit);
    }

    public void Dispose() => _schreiber.Dispose();
}
