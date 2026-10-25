using Cavea.Core.Kanaele;

namespace Cavea.App.Streams;

/// <summary>Öffnet einen Kanal als Stream-Tab bzw. aktiviert den vorhandenen.</summary>
public interface IKanalOeffner
{
    /// <summary>Nur auf dem UI-Thread aufrufen.</summary>
    void Oeffnen(Kanal kanal);
}
