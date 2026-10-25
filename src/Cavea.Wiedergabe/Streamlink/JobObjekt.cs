using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Cavea.Wiedergabe.Streamlink;

/// <summary>
/// Windows-Job-Objekt mit <c>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE</c>: Schließt sich das Handle, beim
/// <see cref="Dispose"/> oder weil Cavea abstürzt, beendet Windows alle zugewiesenen Prozesse samt ihrer Kinder.
/// </summary>
internal sealed partial class JobObjekt : IDisposable
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;

    private readonly JobHandle _handle;

    private JobObjekt(JobHandle handle) => _handle = handle;

    /// <exception cref="Win32Exception">Wenn Windows das Job-Objekt verweigert.</exception>
    public static unsafe JobObjekt Erzeugen()
    {
        var handle = CreateJobObjectW(0, null);
        if (handle.IsInvalid)
        {
            var fehler = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new Win32Exception(fehler, "Das Job-Objekt für Streamlink ließ sich nicht anlegen.");
        }

        var info = new ErweiterteGrenzen { Grundgrenzen = { Flags = JobObjectLimitKillOnJobClose } };
        if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, &info, (uint)sizeof(ErweiterteGrenzen)))
        {
            var fehler = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new Win32Exception(fehler, "Das Job-Objekt für Streamlink ließ sich nicht einrichten.");
        }

        return new JobObjekt(handle);
    }

    /// <summary>Hängt den Prozess an; Kindprozesse, die er danach startet, gehören automatisch dazu.</summary>
    /// <returns>false, wenn Windows die Zuweisung ablehnt (etwa weil der Prozess schon beendet ist).</returns>
    public bool Zuweisen(Process prozess)
    {
        ArgumentNullException.ThrowIfNull(prozess);
        return AssignProcessToJobObject(_handle, prozess.SafeHandle);
    }

    /// <summary>Schließt das Handle und beendet damit alle Prozesse des Jobs.</summary>
    public void Dispose() => _handle.Dispose();

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial JobHandle CreateJobObjectW(nint sicherheit, string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetInformationJobObject(JobHandle job, int klasse, void* info, uint laenge);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(JobHandle job, SafeProcessHandle prozess);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    /// <summary>Handle auf ein Job-Objekt.</summary>
    internal sealed class JobHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public JobHandle()
            : base(ownsHandle: true)
        {
        }

        protected override bool ReleaseHandle() => CloseHandle(handle);
    }

    /// <summary><c>JOBOBJECT_BASIC_LIMIT_INFORMATION</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Grundgrenzen
    {
        public long ProzessZeitgrenze;
        public long JobZeitgrenze;
        public uint Flags;
        public nuint MinimalerArbeitssatz;
        public nuint MaximalerArbeitssatz;
        public uint AktiveProzesse;
        public nuint Affinitaet;
        public uint Prioritaetsklasse;
        public uint Planungsklasse;
    }

    /// <summary><c>IO_COUNTERS</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct EaZaehler
    {
        public ulong Lesevorgaenge;
        public ulong Schreibvorgaenge;
        public ulong AndereVorgaenge;
        public ulong GeleseneBytes;
        public ulong GeschriebeneBytes;
        public ulong AndereBytes;
    }

    /// <summary><c>JOBOBJECT_EXTENDED_LIMIT_INFORMATION</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ErweiterteGrenzen
    {
        public Grundgrenzen Grundgrenzen;
        public EaZaehler Ea;
        public nuint ProzessSpeichergrenze;
        public nuint JobSpeichergrenze;
        public nuint ProzessSpeicherSpitze;
        public nuint JobSpeicherSpitze;
    }
}
