using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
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
/// Format: UTF-8, je Zeile <c>kanal &lt;login&gt;</c> mit Zeilenende <c>\n</c>, höchstens <see cref="MaxBytes"/> Bytes je
/// Verbindung. Der Empfänger nimmt nur vollständige Zeilen mit einem kleingeschriebenen, gültigen Login
/// (<see cref="KanalEingabe"/>) und übergeht alles andere; eine abgeschnittene letzte Zeile öffnet keinen falschen Kanal.
/// Mehr als das Öffnen eines Twitch-Kanals lässt sich darüber nicht auslösen. Namen sind für Tests einstellbar.
/// </remarks>
public sealed class KanalWeitergabe : IDisposable
{
    /// <summary>Größte Nachricht je Verbindung; der Rest wird nicht gelesen.</summary>
    public const int MaxBytes = 1024;

    /// <summary>Höchstzahl der Kanäle je Verbindung.</summary>
    public const int MaxKanaele = Startbefehl.MaxKanaele;

    private const string Praefix = "kanal ";

    /// <summary>Nach so vielen gescheiterten Versuchen in Folge, die Pipe anzulegen, wartet der Empfänger länger.</summary>
    private const int MaxAnlegeFehler = 5;

    /// <summary>Wartezeit nach <see cref="MaxAnlegeFehler"/> Fehlschlägen, bevor es der Empfänger erneut versucht.</summary>
    private static readonly TimeSpan LangePause = TimeSpan.FromSeconds(30);

    /// <summary>So lange darf ein Sender nach dem Verbinden für seine Nachricht brauchen; so lange wartet er auch aufs Lesen.</summary>
    internal static readonly TimeSpan Lesefrist = TimeSpan.FromSeconds(2);

    private readonly string _name;
    private readonly Action<string> _angefragt;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _abbruch = new();
    private readonly Task _lauschen;
    private int _entsorgt;

    private KanalWeitergabe(string name, Action<string> angefragt, ILogger logger)
    {
        _name = name;
        _angefragt = angefragt;
        _logger = logger;
        // Das Token vor dem Start einfangen: Dispose darf die Quelle freigeben, bevor der Task läuft.
        var token = _abbruch.Token;
        _lauschen = Task.Run(() => LauschenAsync(token));
    }

    /// <summary>Der Pipe-Name der echten App: je Nutzer (SID) und Windows-Sitzung.</summary>
    public static string StandardName()
    {
        using var identitaet = WindowsIdentity.GetCurrent();
        using var prozess = Process.GetCurrentProcess();
        return $"Cavea.Kanal.{identitaet.User?.Value ?? "unbekannt"}.{prozess.SessionId}";
    }

    /// <summary>Erste Instanz: nimmt ab jetzt Kanäle weiterer Instanzen an.</summary>
    /// <param name="name">Name der Pipe, etwa <see cref="StandardName"/>.</param>
    /// <param name="angefragt">
    /// Bekommt jeden weitergereichten Kanal (kleingeschriebener, geprüfter Login) auf einem Pool-Thread. Er steht vor dem
    /// Lauschen fest, damit kein früher Kanal verloren geht; seine Ausnahmen werden protokolliert.
    /// </param>
    /// <param name="logger">Protokoll.</param>
    public static KanalWeitergabe Empfangen(string name, Action<string> angefragt, ILogger logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(angefragt);
        ArgumentNullException.ThrowIfNull(logger);
        return new KanalWeitergabe(name, angefragt, logger);
    }

    /// <summary>Weitere Instanz: reicht die Kanäle an die erste weiter.</summary>
    /// <param name="name">Name der Pipe, etwa <see cref="StandardName"/>.</param>
    /// <param name="logins">Geprüfte Logins, etwa aus <see cref="Startbefehl.Kanaele"/>.</param>
    /// <param name="frist">
    /// So lange wird auf die Pipe der ersten Instanz gewartet (sie legt sie gleich nach dem Start an). Danach hat sie noch
    /// <see cref="Lesefrist"/> zum Lesen; insgesamt dauert das Senden also höchstens beides zusammen, auch wenn die erste
    /// Instanz hängt.
    /// </param>
    /// <param name="logger">Protokoll.</param>
    /// <returns>true, wenn die erste Instanz die Nachricht gelesen hat.</returns>
    public static bool Senden(string name, IReadOnlyList<string> logins, TimeSpan frist, ILogger logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(logins);
        ArgumentNullException.ThrowIfNull(logger);
        var zeilen = logins.Where(IstLogin).Distinct(StringComparer.Ordinal).Take(MaxKanaele).ToList();
        if (zeilen.Count == 0)
            return false;

        var nachricht = Encoding.UTF8.GetBytes(string.Concat(zeilen.Select(l => $"{Praefix}{l}\n")));
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
        // WaitForPipeDrain wartet ohne eigene Frist, bis die erste Instanz gelesen hat; die Gesamtfrist hält eine hängende
        // Instanz aus. Läuft sie ab, bleibt der Pool-Thread hängen, bis die erste Instanz liest oder schließt oder dieser
        // Prozess endet; die weitere Instanz beendet sich ohnehin gleich danach.
        var arbeit = Task.Run(() =>
        {
            pipe.Connect(frist);
            pipe.Write(nachricht);
            pipe.Flush();
            pipe.WaitForPipeDrain();
        });
        try
        {
            if (!arbeit.Wait(frist + Lesefrist))
            {
                logger.LogWarning("Die laufende Instanz las die Kanäle nicht rechtzeitig.");
                return false;
            }

            logger.LogInformation("{Anzahl} Kanal/Kanäle an die laufende Instanz weitergereicht.", zeilen.Count);
            return true;
        }
        catch (AggregateException ex) when (ex.InnerException is TimeoutException or IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            logger.LogWarning(ex.InnerException, "Die laufende Instanz nahm die Kanäle nicht an.");
            return false;
        }
    }

    /// <summary>
    /// Liest die Logins aus einer Nachricht: nur vollständige Zeilen (mit <c>\n</c>) mit einem Login, wie ihn
    /// <see cref="Senden"/> schreibt; alles andere wird übergangen.
    /// </summary>
    internal static IReadOnlyList<string> Auswerten(string nachricht)
    {
        var logins = new List<string>();
        var ende = nachricht.LastIndexOf('\n');
        if (ende < 0)
            return logins;

        foreach (var zeile in nachricht[..ende].Split('\n'))
        {
            var text = zeile.TrimEnd('\r');
            if (!text.StartsWith(Praefix, StringComparison.Ordinal))
                continue;
            var login = text[Praefix.Length..];
            if (IstLogin(login) && !logins.Contains(login))
                logins.Add(login);
            if (logins.Count >= MaxKanaele)
                break;
        }

        return logins;
    }

    /// <summary>Ein Login, wie er auf der Pipe steht: gültig und schon kleingeschrieben (keine Adresse, kein @).</summary>
    private static bool IstLogin(string text) => KanalEingabe.LoginAus(text) == text;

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
        try
        {
            await LauschenSchleifeAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "Die Kanal-Weitergabe endete unerwartet; weitere Instanzen holen Cavea nur noch nach vorne.");
        }
    }

    private async Task LauschenSchleifeAsync(CancellationToken ct)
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
                // Etwa wenn ein anderer Prozess die Pipe gerade belegt: kurz warten, nach mehreren Fehlschlägen länger.
                anlegeFehler++;
                if (anlegeFehler == MaxAnlegeFehler)
                    _logger.LogError(ex, "Die Kanal-Weitergabe ließ sich nicht anlegen; bis es wieder klappt, holen weitere Instanzen Cavea nur nach vorne.");
                else if (anlegeFehler < MaxAnlegeFehler)
                    _logger.LogWarning(ex, "Die Kanal-Weitergabe ließ sich nicht anlegen (Versuch {Versuch}).", anlegeFehler);
                try
                {
                    var pause = anlegeFehler >= MaxAnlegeFehler ? LangePause : TimeSpan.FromSeconds(anlegeFehler);
                    await Task.Delay(pause, ct).ConfigureAwait(false);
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
                        Weiterreichen(login);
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

    private void Weiterreichen(string login)
    {
        try
        {
            _angefragt(login);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Der Empfänger der Kanal-Weitergabe hat eine Ausnahme ausgelöst.");
        }
    }

    /// <summary>
    /// Liest bis zum Ende der Verbindung, höchstens <see cref="MaxBytes"/> Bytes. Trödelt der Sender länger als
    /// <see cref="Lesefrist"/>, zählt, was bis dahin da ist (<see cref="Auswerten"/> nimmt davon nur vollständige Zeilen).
    /// </summary>
    private static async Task<string> LesenAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        using var frist = CancellationTokenSource.CreateLinkedTokenSource(ct);
        frist.CancelAfter(Lesefrist);
        var puffer = new byte[MaxBytes];
        var gelesen = 0;
        try
        {
            while (gelesen < puffer.Length)
            {
                var neu = await pipe.ReadAsync(puffer.AsMemory(gelesen), frist.Token).ConfigureAwait(false);
                if (neu == 0)
                    break;
                gelesen += neu;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Lesefrist abgelaufen: die vollständigen Zeilen gelten trotzdem.
        }

        return Encoding.UTF8.GetString(puffer, 0, gelesen);
    }
}
