using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using Cavea.Core.Gemeinsam;
using Cavea.Core.Kanaele;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Start;

/// <summary>
/// Reicht die Kanäle aus dem <see cref="Startbefehl"/> einer weiteren Instanz an die erste weiter, die sie öffnet. Der Weg
/// ist eine benannte Pipe je Windows-Nutzer und -Sitzung, die nur der angemeldete Nutzer öffnen kann:
/// <see cref="PipeOptions.CurrentUserOnly"/> auf beiden Seiten, damit prüft der Sender auch, dass die Pipe diesem
/// Nutzer gehört.
/// </summary>
/// <remarks>
/// Format: UTF-8, je Zeile <c>kanal &lt;login&gt;</c>, höchstens <see cref="MaxBytes"/> Bytes je Verbindung. Der Empfänger
/// prüft jeden Login erneut (<see cref="KanalEingabe"/>) und übergeht alles andere; mehr als das Öffnen eines
/// Twitch-Kanals lässt sich darüber nicht auslösen. Namen sind für Tests einstellbar.
/// </remarks>
public sealed class KanalWeitergabe : IDisposable
{
    /// <summary>Größte Nachricht je Verbindung; der Rest wird nicht gelesen.</summary>
    public const int MaxBytes = 1024;

    /// <summary>Höchstzahl der Kanäle je Verbindung.</summary>
    public const int MaxKanaele = Startbefehl.MaxKanaele;

    private const string Praefix = "kanal ";

    /// <summary>Gibt der Empfänger nach so vielen gescheiterten Versuchen in Folge auf, die Pipe anzulegen.</summary>
    private const int MaxAnlegeFehler = 5;

    /// <summary>So lange darf ein Sender nach dem Verbinden für seine Nachricht brauchen.</summary>
    private static readonly TimeSpan Lesefrist = TimeSpan.FromSeconds(2);

    private readonly string _name;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _abbruch = new();
    private readonly Task _lauschen;
    private int _entsorgt;

    private KanalWeitergabe(string name, ILogger logger)
    {
        _name = name;
        _logger = logger;
        _lauschen = Task.Run(() => LauschenAsync(_abbruch.Token));
    }

    /// <summary>Kommt für jeden weitergereichten Kanal (kleingeschriebener, geprüfter Login) auf einem Pool-Thread.</summary>
    public event EventHandler<string>? KanalAngefragt;

    /// <summary>Der Pipe-Name der echten App: je Nutzer (SID) und Windows-Sitzung.</summary>
    public static string StandardName()
    {
        using var identitaet = WindowsIdentity.GetCurrent();
        using var prozess = Process.GetCurrentProcess();
        return $"Cavea.Kanal.{identitaet.User?.Value ?? "unbekannt"}.{prozess.SessionId}";
    }

    /// <summary>Erste Instanz: nimmt ab jetzt Kanäle weiterer Instanzen an.</summary>
    /// <param name="name">Name der Pipe, etwa <see cref="StandardName"/>.</param>
    /// <param name="logger">Protokoll, auch für Fehler in Empfängern von <see cref="KanalAngefragt"/>.</param>
    public static KanalWeitergabe Empfangen(string name, ILogger logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(logger);
        return new KanalWeitergabe(name, logger);
    }

    /// <summary>Weitere Instanz: reicht die Kanäle an die erste weiter.</summary>
    /// <param name="name">Name der Pipe, etwa <see cref="StandardName"/>.</param>
    /// <param name="logins">Geprüfte Logins, etwa aus <see cref="Startbefehl.Kanaele"/>.</param>
    /// <param name="frist">So lange wird auf die Pipe der ersten Instanz gewartet (sie legt sie gleich nach dem Start an).</param>
    /// <param name="logger">Protokoll.</param>
    /// <returns>true, wenn die erste Instanz die Nachricht angenommen hat.</returns>
    public static bool Senden(string name, IReadOnlyList<string> logins, TimeSpan frist, ILogger logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(logins);
        ArgumentNullException.ThrowIfNull(logger);
        var zeilen = logins.Where(l => KanalEingabe.LoginAus(l) == l).Distinct(StringComparer.Ordinal).Take(MaxKanaele).ToList();
        if (zeilen.Count == 0)
            return false;

        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(frist);
            pipe.Write(Encoding.UTF8.GetBytes(string.Concat(zeilen.Select(l => $"{Praefix}{l}\n"))));
            pipe.Flush();
            pipe.WaitForPipeDrain();
            logger.LogInformation("{Anzahl} Kanal/Kanäle an die laufende Instanz weitergereicht.", zeilen.Count);
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Die laufende Instanz nahm die Kanäle nicht an.");
            return false;
        }
    }

    /// <summary>Liest die Logins aus einer Nachricht; alles andere wird übergangen.</summary>
    internal static IReadOnlyList<string> Auswerten(string nachricht)
    {
        var logins = new List<string>();
        foreach (var zeile in nachricht.Split('\n'))
        {
            var text = zeile.TrimEnd('\r');
            if (!text.StartsWith(Praefix, StringComparison.Ordinal))
                continue;
            if (KanalEingabe.LoginAus(text[Praefix.Length..]) is { } login && !logins.Contains(login))
                logins.Add(login);
            if (logins.Count >= MaxKanaele)
                break;
        }

        return logins;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _entsorgt, 1) != 0)
            return;

        _abbruch.Cancel();
        try
        {
            _lauschen.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException ex)
        {
            _logger.LogDebug(ex, "Die Kanal-Weitergabe endete mit einem Fehler.");
        }

        _abbruch.Dispose();
    }

    private async Task LauschenAsync(CancellationToken ct)
    {
        var anlegeFehler = 0;
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = new NamedPipeServerStream(
                    _name,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                anlegeFehler = 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Etwa wenn ein anderer Prozess die Pipe gerade belegt: kurz warten, nach mehreren Fehlschlägen aufgeben.
                if (++anlegeFehler >= MaxAnlegeFehler)
                {
                    _logger.LogError(ex, "Die Kanal-Weitergabe ließ sich nicht anlegen; weitere Instanzen holen Cavea nur noch nach vorne.");
                    return;
                }

                _logger.LogWarning(ex, "Die Kanal-Weitergabe ließ sich nicht anlegen (Versuch {Versuch}).", anlegeFehler);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(anlegeFehler), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                continue;
            }

            await using (pipe.ConfigureAwait(false))
            {
                try
                {
                    await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    var logins = Auswerten(await LesenAsync(pipe, ct).ConfigureAwait(false));
                    foreach (var login in logins)
                        Ereignisse.Ausloesen(KanalAngefragt, this, login, _logger);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException)
                {
                    // Ein Sender, der abbricht oder trödelt, betrifft nur seine eigene Verbindung.
                    _logger.LogDebug(ex, "Eine Nachricht an die Kanal-Weitergabe ging verloren.");
                }
            }
        }
    }

    private static async Task<string> LesenAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        using var frist = CancellationTokenSource.CreateLinkedTokenSource(ct);
        frist.CancelAfter(Lesefrist);
        var puffer = new byte[MaxBytes];
        var gelesen = 0;
        while (gelesen < puffer.Length)
        {
            var neu = await pipe.ReadAsync(puffer.AsMemory(gelesen), frist.Token).ConfigureAwait(false);
            if (neu == 0)
                break;
            gelesen += neu;
        }

        return Encoding.UTF8.GetString(puffer, 0, gelesen);
    }
}
