using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Infrastruktur;

/// <summary>Öffnet Adressen im Standardbrowser des Nutzers.</summary>
public interface IBrowserStarter
{
    /// <summary>Öffnet eine http(s)-Adresse; andere Schemata werden aus Sicherheitsgründen abgelehnt.</summary>
    /// <returns>false, wenn die Adresse abgelehnt wurde oder sich nicht öffnen ließ.</returns>
    bool Oeffnen(Uri adresse);
}

/// <summary>Zugriff auf die Zwischenablage.</summary>
public interface IZwischenablage
{
    /// <returns>false, wenn die Zwischenablage gerade von einem anderen Programm blockiert ist.</returns>
    bool TextSetzen(string text);
}

/// <summary>Startet den Standardbrowser per Shell (<c>UseShellExecute</c>).</summary>
public sealed class SystemBrowser : IBrowserStarter
{
    private readonly ILogger<SystemBrowser> _logger;

    /// <summary>Erzeugt den Browserstarter.</summary>
    public SystemBrowser(ILogger<SystemBrowser> logger) => _logger = logger;

    /// <summary>Ob die Adresse eine absolute http- oder https-Adresse ist.</summary>
    public static bool IstWebadresse(Uri? adresse) =>
        adresse is { IsAbsoluteUri: true } && (adresse.Scheme == Uri.UriSchemeHttps || adresse.Scheme == Uri.UriSchemeHttp);

    /// <inheritdoc />
    public bool Oeffnen(Uri adresse)
    {
        if (!IstWebadresse(adresse))
        {
            _logger.LogWarning("Adresse mit nicht erlaubtem Schema abgelehnt: {Schema}", adresse?.Scheme);
            return false;
        }

        try
        {
            using var prozess = Process.Start(new ProcessStartInfo(adresse.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Win32Exception ex)
        {
            _logger.LogWarning(ex, "Standardbrowser ließ sich nicht öffnen.");
            return false;
        }
    }
}

/// <summary>Zwischenablage über WPF, mit kurzen Wiederholungen, falls ein anderes Programm sie gerade hält.</summary>
public sealed class WpfZwischenablage : IZwischenablage
{
    private const int Versuche = 5;
    private readonly ILogger<WpfZwischenablage> _logger;

    /// <summary>Erzeugt den Zugriff auf die Zwischenablage.</summary>
    public WpfZwischenablage(ILogger<WpfZwischenablage> logger) => _logger = logger;

    /// <inheritdoc />
    public bool TextSetzen(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        for (var versuch = 1; versuch <= Versuche; versuch++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                return true;
            }
            catch (COMException ex) when (versuch < Versuche)
            {
                _logger.LogDebug(ex, "Zwischenablage belegt, Versuch {Versuch}.", versuch);
                Thread.Sleep(20);
            }
            catch (COMException ex)
            {
                _logger.LogWarning(ex, "Zwischenablage ist blockiert.");
            }
        }

        return false;
    }
}
