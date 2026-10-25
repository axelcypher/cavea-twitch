using System.Runtime.InteropServices;

namespace Cavea.Wiedergabe.Mpv;

/// <summary>Aufrufe in die Client-API von <c>libmpv-2.dll</c> (Version 2.x, siehe mpv/client.h).</summary>
/// <remarks>
/// Alle Funktionen außer <see cref="mpv_wait_event"/> und <see cref="mpv_terminate_destroy"/> sind threadsicher.
/// <see cref="mpv_wait_event"/> darf nur ein Thread gleichzeitig aufrufen, und nach <see cref="mpv_terminate_destroy"/>
/// ist das Handle ungültig.
/// </remarks>
internal static unsafe partial class LibMpv
{
    public const string Bibliothek = "libmpv-2.dll";

    /// <summary>Erwartete Hauptversion der Client-API.</summary>
    public const ulong ApiHauptversion = 2;

    [LibraryImport(Bibliothek)]
    public static partial ulong mpv_client_api_version();

    [LibraryImport(Bibliothek)]
    public static partial nint mpv_create();

    [LibraryImport(Bibliothek)]
    public static partial int mpv_initialize(nint ctx);

    [LibraryImport(Bibliothek)]
    public static partial void mpv_terminate_destroy(nint ctx);

    [LibraryImport(Bibliothek, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int mpv_set_option_string(nint ctx, string name, string data);

    [LibraryImport(Bibliothek)]
    public static partial int mpv_command(nint ctx, byte** args);

    [LibraryImport(Bibliothek)]
    public static partial int mpv_command_async(nint ctx, ulong replyUserdata, byte** args);

    [LibraryImport(Bibliothek, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int mpv_set_property(nint ctx, string name, MpvFormat format, void* data);

    [LibraryImport(Bibliothek, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int mpv_set_property_string(nint ctx, string name, string data);

    [LibraryImport(Bibliothek, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int mpv_get_property(nint ctx, string name, MpvFormat format, void* data);

    [LibraryImport(Bibliothek, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int mpv_observe_property(nint ctx, ulong replyUserdata, string name, MpvFormat format);

    [LibraryImport(Bibliothek)]
    public static partial MpvEvent* mpv_wait_event(nint ctx, double timeout);

    [LibraryImport(Bibliothek)]
    public static partial void mpv_wakeup(nint ctx);

    [LibraryImport(Bibliothek, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int mpv_request_log_messages(nint ctx, string minLevel);

    [LibraryImport(Bibliothek)]
    public static partial byte* mpv_error_string(int error);

    [LibraryImport(Bibliothek)]
    public static partial void mpv_free(void* data);

    /// <summary>Beschreibung eines mpv-Fehlercodes (englisch, von mpv).</summary>
    public static string Fehlertext(int fehler) =>
        Marshal.PtrToStringUTF8((nint)mpv_error_string(fehler)) ?? $"mpv-Fehler {fehler}";

    public static string? Text(byte* zeiger) => zeiger is null ? null : Marshal.PtrToStringUTF8((nint)zeiger);
}

/// <summary><c>mpv_format</c>.</summary>
internal enum MpvFormat
{
    None = 0,
    String = 1,
    OsdString = 2,
    Flag = 3,
    Int64 = 4,
    Double = 5,
    Node = 6,
}

/// <summary><c>mpv_event_id</c>.</summary>
internal enum MpvEreignisArt
{
    None = 0,
    Shutdown = 1,
    LogMessage = 2,
    GetPropertyReply = 3,
    SetPropertyReply = 4,
    CommandReply = 5,
    StartFile = 6,
    EndFile = 7,
    FileLoaded = 8,
    ClientMessage = 16,
    VideoReconfig = 17,
    AudioReconfig = 18,
    Seek = 20,
    PlaybackRestart = 21,
    PropertyChange = 22,
    QueueOverflow = 24,
    Hook = 25,
}

/// <summary><c>mpv_end_file_reason</c>: warum eine Datei endete.</summary>
internal enum MpvEndeGrund
{
    /// <summary>Ende des Streams erreicht.</summary>
    Eof = 0,

    /// <summary>Durch <c>stop</c> oder ein neues <c>loadfile</c> beendet.</summary>
    Stop = 2,

    Quit = 3,

    /// <summary>Fehler beim Öffnen oder Abspielen; <see cref="MpvEventEndFile.Error"/> sagt welcher.</summary>
    Error = 4,

    Redirect = 5,
}

/// <summary><c>mpv_event</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MpvEvent
{
    public MpvEreignisArt EventId;
    public int Error;
    public ulong ReplyUserdata;
    public void* Data;
}

/// <summary><c>mpv_event_property</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MpvEventProperty
{
    public byte* Name;
    public MpvFormat Format;
    public void* Data;
}

/// <summary><c>mpv_event_log_message</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MpvEventLogMessage
{
    public byte* Prefix;
    public byte* Level;
    public byte* Text;
    public int LogLevel;
}

/// <summary><c>mpv_event_end_file</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MpvEventEndFile
{
    public MpvEndeGrund Reason;
    public int Error;
    public long PlaylistEntryId;
    public long PlaylistInsertId;
    public int PlaylistInsertNumEntries;
}

/// <summary><c>mpv_event_client_message</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MpvEventClientMessage
{
    public int NumArgs;
    public byte** Args;
}
