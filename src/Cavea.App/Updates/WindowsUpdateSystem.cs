using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Cavea.App.Infrastruktur;
using Cavea.Core.Updates;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Updates;

/// <summary>
/// Die Windows-Teile des Updaters: ob diese Kopie per MSI installiert ist, der Bestätigungsdialog, die Release-Seite und
/// <c>msiexec</c>.
/// </summary>
/// <remarks>
/// Das MSI beendet die laufende Cavea über den Neustart-Manager von Windows Installer (Cavea beendet sich auf
/// <c>WM_QUERYENDSESSION</c> geordnet) und startet sie danach wieder, weil sie sich mit
/// <see cref="NeustartAnmelden"/> dafür angemeldet hat; siehe <c>installer/Package.wxs</c>.
/// </remarks>
public sealed partial class WindowsUpdateSystem : IUpdateSystem
{
    /// <summary>UpgradeCode des MSI aus <c>installer/Package.wxs</c>; daran erkennt Cavea die Installation.</summary>
    public const string UpgradeCode = "{149FA835-1037-4521-9C18-895B6CEFCAF4}";

    /// <summary>Neustart nur nach einem Update, nicht nach Absturz, Hänger oder einem Neustart von Windows.</summary>
    private const uint NeustartNurNachUpdate = 0x1 | 0x2 | 0x8;

    private readonly IDialogDienst _dialoge;
    private readonly IUiThread _ui;
    private readonly IBrowserStarter _browser;
    private readonly ILogger<WindowsUpdateSystem> _logger;
    private readonly Lazy<bool> _installierbar;

    public WindowsUpdateSystem(IDialogDienst dialoge, IUiThread ui, IBrowserStarter browser, ILogger<WindowsUpdateSystem> logger)
    {
        _dialoge = dialoge;
        _ui = ui;
        _browser = browser;
        _logger = logger;
        _installierbar = new Lazy<bool>(() => IstImInstallOrdner(AppContext.BaseDirectory, InstallOrdner()) && MsiRegistriert());
    }

    /// <inheritdoc />
    public bool Installierbar => _installierbar.Value;

    /// <summary>
    /// Meldet Cavea beim Neustart-Manager von Windows an, damit der Installer sie nach einem Update wieder startet.
    /// </summary>
    public static void NeustartAnmelden(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        var ergebnis = RegisterApplicationRestart(null, NeustartNurNachUpdate);
        if (ergebnis != 0)
            logger.LogWarning("Cavea ließ sich nicht für den Neustart nach Updates anmelden (HRESULT 0x{Code:X8}).", ergebnis);
    }

    /// <inheritdoc />
    public Task<UpdateWahl> BestaetigenAsync(UpdateRelease release, string aktuell, bool installierbar, CancellationToken ct)
    {
        var ergebnis = new TaskCompletionSource<UpdateWahl>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Ausfuehren(() =>
        {
            try
            {
                ergebnis.TrySetResult(_dialoge.UpdateBestaetigen(release, aktuell, installierbar));
            }
            catch (Exception ex)
            {
                ergebnis.TrySetException(ex);
            }
        });
        return ergebnis.Task.WaitAsync(ct);
    }

    /// <inheritdoc />
    public void SeiteOeffnen(string adresse)
    {
        if (!Uri.TryCreate(adresse, UriKind.Absolute, out var uri) || !_browser.Oeffnen(uri))
            _logger.LogWarning("Die Release-Seite {Adresse} ließ sich nicht öffnen.", adresse);
    }

    /// <inheritdoc />
    public string Ordner(string downloads)
    {
        // Ein Cavea mit Administratorrechten schriebe in einen Ordner, den Programme des Nutzers umlenken können, und
        // vererbte die Rechte an msiexec. Tesseras Sonderweg dafür braucht Cavea nicht: Es läuft normal ohne sie.
        if (Environment.IsPrivilegedProcess)
            throw new UpdateFehler("Cavea läuft mit Administratorrechten; das Update bitte aus einem normal gestarteten Cavea installieren.");
        return downloads;
    }

    /// <inheritdoc />
    public async Task<int> InstallierenAsync(string msi, string protokoll, string sha256, CancellationToken ct)
    {
        // Die Datei bleibt bis zum Ende des Installers ohne Schreib- und Löschfreigabe offen: Zwischen der Prüfung unten
        // und der Installation lässt sie sich nicht austauschen.
        using var sperre = GeprueftOeffnen(msi, sha256);

        // Voller Pfad: Ein msiexec.exe anderswo im PATH oder im Arbeitsordner darf nicht starten.
        var msiexec = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
        var start = new ProcessStartInfo(msiexec) { UseShellExecute = false };
        foreach (var argument in new[] { "/i", msi, "/passive", "/norestart", "/l*v", protokoll })
            start.ArgumentList.Add(argument);
        try
        {
            using var prozess = Process.Start(start) ?? throw new UpdateFehler($"{msiexec} ließ sich nicht starten.");
            await prozess.WaitForExitAsync(ct);
            return prozess.ExitCode;
        }
        catch (Win32Exception ex)
        {
            throw new UpdateFehler($"{msiexec} ließ sich nicht starten: {ex.Message}", ex);
        }
    }

    /// <summary>Ob Cavea aus <paramref name="installOrdner"/> läuft.</summary>
    internal static bool IstImInstallOrdner(string laufend, string? installOrdner) =>
        installOrdner is not null
        && string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(laufend)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(installOrdner)),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Öffnet <paramref name="pfad"/> so, dass niemand die Datei ändern oder löschen kann, solange der Strom offen ist
    /// (nur Lesen ist freigegeben), und prüft, dass ihr Inhalt die SHA-256-Prüfsumme <paramref name="sha256"/> hat.
    /// </summary>
    internal static FileStream GeprueftOeffnen(string pfad, string sha256)
    {
        FileStream strom;
        try
        {
            strom = new FileStream(pfad, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UpdateFehler($"{pfad} ließ sich nicht öffnen: {ex.Message}", ex);
        }

        try
        {
            var tatsaechlich = Convert.ToHexStringLower(SHA256.HashData(strom));
            if (tatsaechlich != sha256)
                throw new UpdateFehler($"{pfad} hat sich nach der Prüfung verändert; es wurde nicht installiert.");
            return strom;
        }
        catch
        {
            strom.Dispose();
            throw;
        }
    }

    /// <summary>Der Ordner, in den das MSI installiert (<c>C:\Program Files\Cavea</c>).</summary>
    private static string? InstallOrdner()
    {
        var programme = Environment.GetEnvironmentVariable("ProgramW6432");
        if (string.IsNullOrWhiteSpace(programme))
            programme = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return string.IsNullOrWhiteSpace(programme) ? null : Path.Combine(programme, "Cavea");
    }

    /// <summary>Ob Windows Installer ein Produkt mit dem UpgradeCode von Cavea kennt.</summary>
    private static unsafe bool MsiRegistriert()
    {
        var produkt = stackalloc char[39];
        return MsiEnumRelatedProducts(UpgradeCode, 0, 0, produkt) == 0;
    }

    [LibraryImport("msi.dll", EntryPoint = "MsiEnumRelatedProductsW", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial uint MsiEnumRelatedProducts(string upgradeCode, uint reserviert, uint index, char* produktCode);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int RegisterApplicationRestart(string? befehlszeile, uint flags);
}
