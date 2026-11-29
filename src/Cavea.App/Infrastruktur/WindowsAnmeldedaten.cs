using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Cavea.Core.Anmeldedaten;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Infrastruktur;

/// <summary>
/// Liest und schreibt generische Einträge der Windows-Anmeldeinformationsverwaltung (Windows-Tresor) des angemeldeten
/// Nutzers, wie Scry und Castellan: Der Zielname gilt wörtlich, angelegt etwa mit
/// <c>cmdkey /generic:apps/windows/cavea/oauth/CLIENT_ID /user:latinum /pass</c>. Werte und Kennwörter erscheinen nie
/// im Log.
/// </summary>
public sealed partial class WindowsAnmeldedaten(ILogger<WindowsAnmeldedaten> logger) : IAnmeldedaten, IAnmeldedatenSchreiber
{
    private const uint TypGenerisch = 1;
    private const uint DauerRechner = 2;
    private const int FehlerNichtGefunden = 1168;

    /// <summary>Größtes Kennwort, das Windows annimmt (CRED_MAX_CREDENTIAL_BLOB_SIZE), in Bytes.</summary>
    internal const int MaxKennwortBytes = 5 * 512;

    /// <inheritdoc />
    public bool Vorhanden(string ziel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ziel);
        if (!CredRead(ziel, TypGenerisch, 0, out var eintrag))
        {
            var fehler = Marshal.GetLastPInvokeError();
            if (fehler != FehlerNichtGefunden)
                logger.LogWarning("Der Eintrag {Ziel} der Windows-Anmeldeinformationsverwaltung ließ sich nicht lesen (Fehler {Code}).", ziel, fehler);
            return false;
        }

        try
        {
            // Nur die Länge zählt; der Wert wird nicht kopiert.
            var daten = Marshal.PtrToStructure<Anmeldeinformation>(eintrag);
            return daten.KennwortLaenge > 0 && daten.Kennwort != 0;
        }
        finally
        {
            CredFree(eintrag);
        }
    }

    /// <inheritdoc />
    public void Schreiben(string ziel, string wert)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ziel);
        ArgumentException.ThrowIfNullOrEmpty(wert);
        var bytes = Encoding.Unicode.GetBytes(wert);
        var halter = default(GCHandle);
        var zielZeiger = (nint)0;
        var nutzerZeiger = (nint)0;
        try
        {
            if (bytes.Length > MaxKennwortBytes)
                throw new ArgumentException($"Der Wert ist zu lang (höchstens {MaxKennwortBytes / 2} Zeichen).", nameof(wert));

            halter = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            zielZeiger = Marshal.StringToHGlobalUni(ziel);
            nutzerZeiger = Marshal.StringToHGlobalUni(IAnmeldedatenSchreiber.Benutzer);
            var eintrag = new Anmeldeinformation
            {
                Typ = TypGenerisch,
                Ziel = zielZeiger,
                KennwortLaenge = (uint)bytes.Length,
                Kennwort = halter.AddrOfPinnedObject(),
                Dauer = DauerRechner,
                Nutzername = nutzerZeiger,
            };
            if (!CredWrite(in eintrag, 0))
            {
                var fehler = Marshal.GetLastPInvokeError();
                logger.LogWarning("Der Eintrag {Ziel} ließ sich nicht in der Windows-Anmeldeinformationsverwaltung speichern (Fehler {Code}).", ziel, fehler);
                throw new Win32Exception(fehler, $"Der Eintrag „{ziel}“ ließ sich nicht im Windows-Tresor speichern.");
            }

            logger.LogInformation("Eintrag {Ziel} in der Windows-Anmeldeinformationsverwaltung gespeichert.", ziel);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            if (halter.IsAllocated)
                halter.Free();
            Marshal.FreeHGlobal(zielZeiger);
            Marshal.FreeHGlobal(nutzerZeiger);
        }
    }

    /// <inheritdoc />
    public string? Lesen(string ziel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ziel);
        if (!CredRead(ziel, TypGenerisch, 0, out var eintrag))
        {
            var fehler = Marshal.GetLastPInvokeError();
            if (fehler != FehlerNichtGefunden)
                logger.LogWarning("Der Eintrag {Ziel} der Windows-Anmeldeinformationsverwaltung ließ sich nicht lesen (Fehler {Code}).", ziel, fehler);
            return null;
        }

        try
        {
            var daten = Marshal.PtrToStructure<Anmeldeinformation>(eintrag);
            if (daten.KennwortLaenge == 0 || daten.Kennwort == 0)
                return null;

            var bytes = new byte[daten.KennwortLaenge];
            Marshal.Copy(daten.Kennwort, bytes, 0, bytes.Length);
            try
            {
                var wert = Dekodieren(bytes);
                if (wert is null)
                    logger.LogWarning("Der Eintrag {Ziel} der Windows-Anmeldeinformationsverwaltung ist weder UTF-16 noch UTF-8.", ziel);
                return string.IsNullOrWhiteSpace(wert) ? null : wert.Trim();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        finally
        {
            CredFree(eintrag);
        }
    }

    /// <summary>
    /// UTF-16LE, wie <c>cmdkey</c> und die Systemsteuerung schreiben, wenn der Inhalt danach aussieht (Nullbytes,
    /// gerade Länge), sonst UTF-8 (Git Credential Manager und andere); null, wenn beides nicht passt.
    /// </summary>
    internal static string? Dekodieren(byte[] bytes)
    {
        var utf16 = new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true);
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        if (Array.IndexOf(bytes, (byte)0) >= 0 && bytes.Length % 2 == 0 && Versuchen(utf16, bytes) is { } text16)
            return text16.TrimEnd('\0');
        return Versuchen(utf8, bytes) ?? (bytes.Length % 2 == 0 ? Versuchen(utf16, bytes)?.TrimEnd('\0') : null);
    }

    private static string? Versuchen(Encoding kodierung, byte[] bytes)
    {
        try
        {
            return kodierung.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>CREDENTIALW; gelesen werden nur die Felder bis zum Kennwort, geschrieben auch Dauer und Nutzername.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Anmeldeinformation
    {
        public uint Flags;
        public uint Typ;
        public nint Ziel;
        public nint Kommentar;
        public uint ZuletztGeschriebenNiedrig;
        public uint ZuletztGeschriebenHoch;
        public uint KennwortLaenge;
        public nint Kennwort;
        public uint Dauer;
        public uint AttributAnzahl;
        public nint Attribute;
        public nint ZielAlias;
        public nint Nutzername;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredRead(string ziel, uint typ, uint flags, out nint eintrag);

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredWrite(in Anmeldeinformation eintrag, uint flags);

    [LibraryImport("advapi32.dll")]
    private static partial void CredFree(nint puffer);
}
