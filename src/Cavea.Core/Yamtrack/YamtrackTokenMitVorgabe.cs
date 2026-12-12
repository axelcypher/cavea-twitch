using Cavea.Core.Anmeldedaten;

namespace Cavea.Core.Yamtrack;

/// <summary>
/// Token-Speicher mit Vorgabe: Steht das Token im Windows-Tresor (<see cref="Zugang.YamtrackToken"/>), gilt es, und der
/// eigene Speicher bleibt unberührt; Speichern und Löschen ändern dann nichts. Sonst reicht er alles an den eigenen
/// Speicher weiter. Maßgeblich ist der Stand von <see cref="ZugangsvorgabenQuelle.Aktuell"/> beim Aufruf.
/// </summary>
public sealed class YamtrackTokenMitVorgabe(ZugangsvorgabenQuelle vorgaben, IYamtrackTokenSpeicher speicher) : IYamtrackTokenSpeicher
{
    /// <inheritdoc />
    public Task<string?> LadenAsync(CancellationToken ct) =>
        vorgaben.Aktuell.YamtrackToken is { } token ? Task.FromResult<string?>(token) : speicher.LadenAsync(ct);

    /// <inheritdoc />
    public Task SpeichernAsync(string? token, CancellationToken ct) =>
        vorgaben.Aktuell.YamtrackToken is null ? speicher.SpeichernAsync(token, ct) : Task.CompletedTask;
}
