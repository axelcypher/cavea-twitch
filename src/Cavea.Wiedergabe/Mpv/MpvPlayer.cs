using System.Runtime.InteropServices;
using Cavea.Core.Einstellungen;
using Microsoft.Extensions.Logging;

namespace Cavea.Wiedergabe.Mpv;

/// <summary>
/// Eine libmpv-Instanz, die in ein fremdes Fenster zeichnet (<c>wid</c>), mit eigenem Ereignis-Thread um
/// <c>mpv_wait_event</c>. Der Ereignis-Thread zerstört mpv am Ende auch selbst, damit nie zwei Threads gleichzeitig
/// in <c>mpv_wait_event</c> und <c>mpv_terminate_destroy</c> stecken.
/// </summary>
/// <remarks>
/// Nicht auf dem UI-Thread blockierend verwenden: mpv legt sein Videofenster als Kind des übergebenen Fensters an
/// und braucht dafür eine laufende Nachrichtenschleife auf dessen Thread.
/// </remarks>
internal sealed class MpvPlayer : IMpvPlayer
{
    private const ulong KennungLaden = 1;
    private const ulong KennungAnhalten = 2;
    private const int LogStufeFehler = 20;
    private static readonly TimeSpan Abbaufrist = TimeSpan.FromSeconds(10);

    private readonly Lock _sperre = new();
    private readonly Action<MpvSignal> _empfaenger;
    private readonly ILogger _logger;
    private readonly TaskCompletionSource _abgebaut = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private nint _handle;
    private volatile bool _freigabeAngefordert;
    private int _freigegeben;

    private MpvPlayer(nint handle, Action<MpvSignal> empfaenger, ILogger logger)
    {
        _handle = handle;
        _empfaenger = empfaenger;
        _logger = logger;
        var ereignisThread = new Thread(() => EreignisSchleife(handle)) { IsBackground = true, Name = "mpv-Ereignisse" };
        ereignisThread.Start();
    }

    /// <summary>Erzeugt und initialisiert mpv für das Fenster und startet den Ereignis-Thread.</summary>
    /// <exception cref="MpvFehler">Wenn mpv eine Option ablehnt oder sich nicht initialisieren lässt.</exception>
    /// <exception cref="DllNotFoundException">Wenn libmpv-2.dll fehlt.</exception>
    public static MpvPlayer Erzeugen(nint fensterhandle, MpvStart start, Action<MpvSignal> empfaenger, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(empfaenger);
        ArgumentNullException.ThrowIfNull(logger);
        if (fensterhandle == 0)
            throw new ArgumentException("mpv braucht ein Fenster zum Zeichnen.", nameof(fensterhandle));

        var version = LibMpv.mpv_client_api_version();
        if (version >> 16 != LibMpv.ApiHauptversion)
            throw new MpvFehler($"libmpv-2.dll bietet die Client-API {version >> 16}.{version & 0xFFFF}, erwartet wird {LibMpv.ApiHauptversion}.x.", 0);

        var handle = LibMpv.mpv_create();
        if (handle == 0)
            throw new MpvFehler("mpv_create ist fehlgeschlagen.", 0);

        try
        {
            foreach (var (name, wert) in MpvOptionen.Erstellen(fensterhandle, start))
                Pruefen(LibMpv.mpv_set_option_string(handle, name, wert), $"Option {name}={wert}");
            Pruefen(LibMpv.mpv_request_log_messages(handle, "warn"), "Logmeldungen anfordern");
            Pruefen(LibMpv.mpv_initialize(handle), "mpv_initialize");

            var eigenschaften = MpvOptionen.BeobachteteEigenschaften;
            for (var i = 0; i < eigenschaften.Count; i++)
                Pruefen(LibMpv.mpv_observe_property(handle, (ulong)i + 1, eigenschaften[i], MpvFormat.Flag), $"Beobachten von {eigenschaften[i]}");
            foreach (var belegung in MpvOptionen.Tastenbelegungen)
                Pruefen(Befehl(handle, belegung, asynchron: false, kennung: 0), string.Join(' ', belegung));

            VersionProtokollieren(handle, logger);
        }
        catch
        {
            LibMpv.mpv_terminate_destroy(handle);
            throw;
        }

        return new MpvPlayer(handle, empfaenger, logger);
    }

    public void Laden(Uri adresse)
    {
        ArgumentNullException.ThrowIfNull(adresse);
        BefehlAsynchron(KennungLaden, ["loadfile", adresse.AbsoluteUri, "replace"]);
    }

    public void Anhalten() => BefehlAsynchron(KennungAnhalten, ["stop"]);

    public unsafe void LautstaerkeSetzen(int lautstaerke)
    {
        double wert = Lautstaerke.Begrenzen(lautstaerke);
        lock (_sperre)
        {
            if (_handle != 0)
                Pruefen(LibMpv.mpv_set_property(_handle, "volume", MpvFormat.Double, &wert), "volume");
        }
    }

    public void StummSetzen(bool stumm)
    {
        lock (_sperre)
        {
            if (_handle != 0)
                Pruefen(LibMpv.mpv_set_property_string(_handle, "mute", stumm ? "yes" : "no"), "mute");
        }
    }

    public void VideoSetzen(bool sichtbar)
    {
        lock (_sperre)
        {
            if (_handle != 0)
                Pruefen(LibMpv.mpv_set_property_string(_handle, "vid", MpvOptionen.Videospur(sichtbar)), "vid");
        }
    }

    /// <summary>Beendet den Ereignis-Thread und wartet, bis mpv zerstört ist und das Fenster nicht mehr benutzt.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _freigegeben, 1) == 0)
        {
            _freigabeAngefordert = true;
            lock (_sperre)
            {
                if (_handle != 0)
                    LibMpv.mpv_wakeup(_handle);
            }
        }

        try
        {
            await _abgebaut.Task.WaitAsync(Abbaufrist).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _logger.LogError("mpv hat sich nicht innerhalb von {Sekunden} s beendet.", Abbaufrist.TotalSeconds);
        }
    }

    private unsafe void EreignisSchleife(nint handle)
    {
        var unerwartet = false;
        try
        {
            while (!_freigabeAngefordert)
            {
                var ereignis = LibMpv.mpv_wait_event(handle, -1);
                if (_freigabeAngefordert)
                    break;
                if (ereignis->EventId == MpvEreignisArt.Shutdown)
                {
                    unerwartet = true;
                    break;
                }

                Verarbeiten(ereignis);
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Die mpv-Ereignisschleife ist abgebrochen.");
            unerwartet = !_freigabeAngefordert;
        }
        finally
        {
            lock (_sperre)
                _handle = 0;
            LibMpv.mpv_terminate_destroy(handle);
            _abgebaut.TrySetResult();
            if (unerwartet)
            {
                _logger.LogWarning("mpv hat sich unerwartet beendet.");
                Melden(new MpvBeendet());
            }
        }
    }

    private unsafe void Verarbeiten(MpvEvent* ereignis)
    {
        switch (ereignis->EventId)
        {
            case MpvEreignisArt.LogMessage:
                Protokollieren((MpvEventLogMessage*)ereignis->Data);
                break;
            case MpvEreignisArt.PropertyChange:
                var eigenschaft = (MpvEventProperty*)ereignis->Data;
                bool? wert = eigenschaft->Format == MpvFormat.Flag && eigenschaft->Data is not null ? *(int*)eigenschaft->Data != 0 : null;
                Melden(new MpvEigenschaftGeaendert(LibMpv.Text(eigenschaft->Name) ?? string.Empty, wert));
                break;
            case MpvEreignisArt.StartFile:
                Melden(new MpvDateiStartet());
                break;
            case MpvEreignisArt.FileLoaded:
                Melden(new MpvDateiGeladen());
                break;
            case MpvEreignisArt.PlaybackRestart:
                Melden(new MpvWiedergabeBegonnen());
                break;
            case MpvEreignisArt.EndFile:
                var ende = (MpvEventEndFile*)ereignis->Data;
                Melden(new MpvDateiende(ende->Reason, ende->Reason == MpvEndeGrund.Error ? LibMpv.Fehlertext(ende->Error) : null));
                break;
            case MpvEreignisArt.ClientMessage:
                KlickAuswerten((MpvEventClientMessage*)ereignis->Data);
                break;
            case MpvEreignisArt.CommandReply when ereignis->Error < 0:
                var befehl = ereignis->ReplyUserdata switch
                {
                    KennungLaden => "loadfile",
                    KennungAnhalten => "stop",
                    _ => "unbekannt",
                };
                Melden(new MpvBefehlFehlgeschlagen(befehl, LibMpv.Fehlertext(ereignis->Error)));
                break;
            case MpvEreignisArt.QueueOverflow:
                _logger.LogWarning("Die mpv-Ereigniswarteschlange ist übergelaufen; Ereignisse gingen verloren.");
                break;
        }
    }

    private unsafe void KlickAuswerten(MpvEventClientMessage* nachricht)
    {
        if (nachricht->NumArgs < 1)
            return;
        switch (LibMpv.Text(nachricht->Args[0]))
        {
            case MpvOptionen.KlickNachricht:
                Melden(new MpvKlick(Doppelt: false));
                break;
            case MpvOptionen.DoppelklickNachricht:
                Melden(new MpvKlick(Doppelt: true));
                break;
        }
    }

    private unsafe void Protokollieren(MpvEventLogMessage* meldung)
    {
        var text = LibMpv.Text(meldung->Text)?.TrimEnd();
        if (string.IsNullOrEmpty(text))
            return;
        var stufe = meldung->LogLevel <= LogStufeFehler ? LogLevel.Error : LogLevel.Warning;
        _logger.Log(stufe, "mpv [{Bereich}] {Meldung}", LibMpv.Text(meldung->Prefix), text);
    }

    private void Melden(MpvSignal signal)
    {
        try
        {
            _empfaenger(signal);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Ein mpv-Signal ({Signal}) ließ sich nicht zustellen.", signal.GetType().Name);
        }
    }

    private void BefehlAsynchron(ulong kennung, string[] argumente)
    {
        lock (_sperre)
        {
            if (_handle == 0)
            {
                _logger.LogDebug("mpv-Befehl {Befehl} nach dem Beenden verworfen.", argumente[0]);
                return;
            }

            Pruefen(Befehl(_handle, argumente, asynchron: true, kennung), argumente[0]);
        }
    }

    private static unsafe int Befehl(nint handle, string[] argumente, bool asynchron, ulong kennung)
    {
        var zeiger = new byte*[argumente.Length + 1];
        try
        {
            for (var i = 0; i < argumente.Length; i++)
                zeiger[i] = (byte*)Marshal.StringToCoTaskMemUTF8(argumente[i]);
            fixed (byte** argv = zeiger)
                return asynchron ? LibMpv.mpv_command_async(handle, kennung, argv) : LibMpv.mpv_command(handle, argv);
        }
        finally
        {
            foreach (var z in zeiger)
            {
                if (z is not null)
                    Marshal.FreeCoTaskMem((nint)z);
            }
        }
    }

    private static unsafe void VersionProtokollieren(nint handle, ILogger logger)
    {
        byte* text = null;
        if (LibMpv.mpv_get_property(handle, "mpv-version", MpvFormat.String, &text) < 0 || text is null)
            return;
        try
        {
            logger.LogInformation("libmpv bereit: {Version}", LibMpv.Text(text));
        }
        finally
        {
            LibMpv.mpv_free(text);
        }
    }

    private static void Pruefen(int ergebnis, string vorgang)
    {
        if (ergebnis < 0)
            throw new MpvFehler($"mpv: {vorgang} fehlgeschlagen ({LibMpv.Fehlertext(ergebnis)}).", ergebnis);
    }
}

/// <summary>Erzeugt echte <see cref="MpvPlayer"/>.</summary>
internal sealed class MpvPlayerFabrik(ILoggerFactory loggerFactory) : IMpvPlayerFabrik
{
    public IMpvPlayer Erzeugen(nint fensterhandle, MpvStart start, Action<MpvSignal> empfaenger) =>
        MpvPlayer.Erzeugen(fensterhandle, start, empfaenger, loggerFactory.CreateLogger<MpvPlayer>());
}

/// <summary>Prüft, ob eine passende libmpv-2.dll geladen werden kann.</summary>
internal static unsafe class LibmpvPruefung
{
    /// <returns>Eine nutzertaugliche Erklärung oder null, wenn libmpv bereitsteht.</returns>
    public static string? Problem()
    {
        if (!NativeLibrary.TryLoad(LibMpv.Bibliothek, typeof(LibMpv).Assembly, null, out var bibliothek))
            return "Der Videoplayer fehlt: libmpv-2.dll liegt nicht neben Cavea. Lade sie mit tools\\Get-Libmpv.ps1 herunter.";
        if (!NativeLibrary.TryGetExport(bibliothek, "mpv_client_api_version", out var funktion))
            return "libmpv-2.dll ist unvollständig oder beschädigt. Lade sie mit tools\\Get-Libmpv.ps1 neu herunter.";

        var version = ((delegate* unmanaged<ulong>)funktion)();
        return version >> 16 == LibMpv.ApiHauptversion
            ? null
            : $"libmpv-2.dll bietet die Client-API {version >> 16}.{version & 0xFFFF}, Cavea braucht {LibMpv.ApiHauptversion}.x. Lade eine passende Version mit tools\\Get-Libmpv.ps1.";
    }
}
