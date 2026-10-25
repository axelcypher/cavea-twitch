using Cavea.Wiedergabe.Mpv;

namespace Cavea.App.Streams;

/// <summary>Erzeugt das Steuerelement, in dem mpv zeichnet; je Stream genau einmal.</summary>
public interface IMpvFensterFabrik
{
    /// <summary>Nur auf dem UI-Thread aufrufen.</summary>
    IMpvFenster Erzeugen();
}

/// <summary>Erzeugt <see cref="MpvHost"/>-Steuerelemente.</summary>
public sealed class MpvHostFabrik : IMpvFensterFabrik
{
    /// <inheritdoc />
    public IMpvFenster Erzeugen() => new MpvHost();
}
