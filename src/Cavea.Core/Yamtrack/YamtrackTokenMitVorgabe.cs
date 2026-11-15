using Cavea.Core.Anmeldedaten;

namespace Cavea.Core.Yamtrack;

/// <summary>
/// Token-Speicher mit Vorgabe: Steht das Token in der Windows-Anmeldeinformationsverwaltung
/// (<see cref="Zugangsvorgaben.YamtrackTokenZiel"/>), gilt es, und der eigene Speicher bleibt unberührt; Speichern und
/// Löschen ändern dann nichts. Sonst reicht er alles an den eigenen Speicher weiter.
/// </summary>
public sealed class YamtrackTokenMitVorgabe(Zugangsvorgaben vorgaben, IYamtrackTokenSpeicher speicher) : IYamtrackTokenSpeicher
{
    /// <inheritdoc />
    public Task<string?> LadenAsync(CancellationToken ct) =>
        vorgaben.YamtrackToken is { } token ? Task.FromResult<string?>(token) : speicher.LadenAsync(ct);

    /// <inheritdoc />
    public Task SpeichernAsync(string? token, CancellationToken ct) =>
        vorgaben.YamtrackToken is null ? speicher.SpeichernAsync(token, ct) : Task.CompletedTask;
}
