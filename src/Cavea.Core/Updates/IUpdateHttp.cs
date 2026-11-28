namespace Cavea.Core.Updates;

/// <summary>Eine Anfrage an GitHub. Das Token erscheint nie in <see cref="ToString"/> und damit in keinem Log.</summary>
public sealed class UpdateAnfrage
{
    /// <param name="adresse">Adresse auf <c>api.github.com</c>.</param>
    /// <param name="maxGroesse">Größte angenommene Antwort in Bytes.</param>
    /// <param name="token">Token für <c>Authorization: Bearer</c>, nur an <c>api.github.com</c>; null: ohne Anmeldung.</param>
    /// <param name="etag">ETag der letzten Antwort (<c>If-None-Match</c>).</param>
    public UpdateAnfrage(string adresse, long maxGroesse, string? token, string? etag = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adresse);
        Adresse = adresse;
        MaxGroesse = maxGroesse;
        Token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        ETag = etag;
    }

    public string Adresse { get; }

    public long MaxGroesse { get; }

    public string? Token { get; }

    public string? ETag { get; }

    /// <summary>Nur die Adresse, nie das Token.</summary>
    public override string ToString() => Adresse;
}

/// <summary>Eine Antwort von GitHub.</summary>
/// <param name="Status">HTTP-Status (nach einer verfolgten Umleitung der des Speicher-Hosts).</param>
/// <param name="ETag">ETag der Antwort.</param>
/// <param name="Inhalt">Der Körper.</param>
public sealed record UpdateAntwort(int Status, string? ETag, byte[] Inhalt);

/// <summary>Das Netz des Updaters (in Tests eine Fälschung).</summary>
public interface IUpdateHttp
{
    /// <summary>Ruft die Release-Liste der API ab (<c>Accept: application/vnd.github+json</c>, mit ETag).</summary>
    /// <exception cref="UpdateFehler">Wenn GitHub nicht erreichbar ist oder die Antwort zu groß.</exception>
    Task<UpdateAntwort> AbrufenAsync(UpdateAnfrage anfrage, CancellationToken ct);

    /// <summary>
    /// Lädt ein Asset über seine API-Adresse (<c>Accept: application/octet-stream</c>). Die Umleitung auf den
    /// Speicher-Host verfolgt die Methode selbst, nur zu den erlaubten Hosts und ohne <c>Authorization</c>.
    /// </summary>
    /// <param name="anfrage">Die API-Adresse des Assets.</param>
    /// <param name="frist">Längste Dauer des ganzen Abrufs.</param>
    /// <param name="fortschritt">Erhält die bisher geladenen Bytes und, wenn bekannt, die Gesamtgröße.</param>
    /// <param name="ct">Abbruch.</param>
    /// <exception cref="UpdateFehler">Wenn GitHub nicht erreichbar ist, falsch umleitet, die Frist abläuft oder die Datei zu groß ist.</exception>
    Task<UpdateAntwort> LadenAsync(UpdateAnfrage anfrage, TimeSpan frist, Action<long, long?> fortschritt, CancellationToken ct);
}
