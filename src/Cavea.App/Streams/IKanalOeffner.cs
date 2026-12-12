using Cavea.Core.Kanaele;

namespace Cavea.App.Streams;

/// <summary>Öffnet einen Kanal als Stream-Tab bzw. aktiviert den vorhandenen und nennt den Kanal im Vordergrund.</summary>
public interface IKanalOeffner
{
    /// <summary>Kanal des Streams im Vordergrund (bei Multiview die ausgewählte Kachel); null ohne offenen Stream.</summary>
    Kanal? VordergrundKanal { get; }

    /// <summary>Der Stream im Vordergrund bzw. die ausgewählte Kachel hat gewechselt; kommt auf dem UI-Thread.</summary>
    event EventHandler? VordergrundGeaendert;

    /// <summary>Nur auf dem UI-Thread aufrufen.</summary>
    void Oeffnen(Kanal kanal);
}
