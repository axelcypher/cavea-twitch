using Cavea.Core.Gemeinsam;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Streams;

/// <summary>
/// Session-Vorrang: Platz 1 ist für die laufende Sitzung an einen Stream angeheftet und schlägt Vordergrund
/// und Rangfolge. Wird nicht gespeichert.
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden.</remarks>
public sealed class SessionVorrang
{
    private readonly ILogger<SessionVorrang> _logger;

    /// <summary>Erzeugt einen leeren Vorrang (nichts angeheftet).</summary>
    public SessionVorrang(ILogger<SessionVorrang> logger) => _logger = logger;

    /// <summary>Angehefteter Kanal oder null.</summary>
    public string? KanalId { get; private set; }

    /// <summary>Die Anheftung hat sich geändert.</summary>
    public event EventHandler? Geaendert;

    /// <summary>Heftet Platz 1 an den Kanal bzw. löst die Anheftung, wenn er schon angeheftet ist.</summary>
    public void Umschalten(string kanalId)
    {
        ArgumentException.ThrowIfNullOrEmpty(kanalId);
        KanalId = KanalId == kanalId ? null : kanalId;
        Ereignisse.Ausloesen(Geaendert, this, _logger);
    }

    /// <summary>Löst die Anheftung, falls sie diesem Kanal gilt (etwa weil sein Stream geschlossen wurde).</summary>
    public void Freigeben(string kanalId)
    {
        if (KanalId != kanalId)
            return;
        KanalId = null;
        Ereignisse.Ausloesen(Geaendert, this, _logger);
    }
}
