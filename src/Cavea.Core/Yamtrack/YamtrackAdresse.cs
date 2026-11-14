namespace Cavea.Core.Yamtrack;

/// <summary>Prüft die eingegebene Adresse der eigenen Yamtrack-Instanz und baut daraus die API-Endpunkte.</summary>
public static class YamtrackAdresse
{
    private const string ApiPfad = "api/tracker/v1/";

    /// <summary>
    /// Liest eine Adresse wie „https://yamtrack.example.org“ oder „yamtrack.example.org/unterpfad“; ohne Schema gilt https.
    /// </summary>
    /// <returns>Die Basisadresse mit abschließendem Schrägstrich oder null, wenn die Eingabe keine http(s)-Adresse ist.</returns>
    public static Uri? Lesen(string? eingabe)
    {
        var text = eingabe?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var adresse)
            || (adresse.Scheme != Uri.UriSchemeHttps && adresse.Scheme != Uri.UriSchemeHttp)
            || string.IsNullOrEmpty(adresse.Host)
            || !string.IsNullOrEmpty(adresse.Query)
            || !string.IsNullOrEmpty(adresse.Fragment))
        {
            return null;
        }

        var basis = adresse.GetLeftPart(UriPartial.Path);
        return new Uri(basis.EndsWith('/') ? basis : basis + "/");
    }

    /// <summary>Endpunkt unterhalb von <c>api/tracker/v1/</c>, etwa „me“ oder „scrobble“.</summary>
    public static Uri Endpunkt(Uri basis, string name)
    {
        ArgumentNullException.ThrowIfNull(basis);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var mitSchraegstrich = basis.AbsoluteUri.EndsWith('/') ? basis : new Uri(basis.AbsoluteUri + "/");
        return new Uri(mitSchraegstrich, ApiPfad + name);
    }
}
