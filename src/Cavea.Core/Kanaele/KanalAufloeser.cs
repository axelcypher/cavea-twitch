using Cavea.Core.Twitch;

namespace Cavea.Core.Kanaele;

/// <summary>Löst Eingaben wie „papaplatte“, „@papaplatte“ oder „https://www.twitch.tv/papaplatte/videos“ über Helix auf.</summary>
internal sealed class KanalAufloeser(IHelixClient helix) : IKanalAufloeser
{
    /// <remarks>Ungültige Eingaben ergeben null, ohne Twitch zu fragen.</remarks>
    public async Task<Kanal?> AufloesenAsync(string eingabe, CancellationToken ct)
    {
        if (KanalEingabe.LoginAus(eingabe) is not { } login)
            return null;

        var nutzer = await helix.NutzerNachLoginAsync([login], ct).ConfigureAwait(false);
        return nutzer.FirstOrDefault(n => string.Equals(n.Login, login, StringComparison.OrdinalIgnoreCase))?.AlsKanal();
    }

    public Task<IReadOnlyList<Kanal>> GefolgteKanaeleAsync(CancellationToken ct) => helix.GefolgteKanaeleAsync(ct);
}
