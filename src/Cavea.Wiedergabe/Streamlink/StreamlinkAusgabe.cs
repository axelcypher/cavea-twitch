using System.Text.RegularExpressions;

namespace Cavea.Wiedergabe.Streamlink;

internal enum StreamlinkZeilenArt
{
    Sonstiges,

    /// <summary>Der lokale Server läuft; <see cref="StreamlinkZeile.Wert"/> ist seine Adresse.</summary>
    Adresse,

    /// <summary>„No playable streams found on this URL“.</summary>
    KeineStreams,

    /// <summary>„The specified stream(s) '…' could not be found“; <see cref="StreamlinkZeile.Wert"/> ist die Qualität.</summary>
    QualitaetFehlt,

    /// <summary>Abschließende Fehlerzeile „error: …“; <see cref="StreamlinkZeile.Wert"/> ist der Text danach.</summary>
    Fehler,

    /// <summary>Fehler des Twitch-Plugins (etwa gesperrter Inhalt), kommt vor „No playable streams“.</summary>
    PluginFehler,

    /// <summary>Werbepause, deren Segmente Streamlink herausfiltert.</summary>
    Werbung,

    /// <summary>Sonstige Warnung oder Fehlermeldung im Log.</summary>
    Warnung,
}

/// <summary>Eine eingeordnete Ausgabezeile von Streamlink.</summary>
internal readonly record struct StreamlinkZeile(StreamlinkZeilenArt Art, string Text, string? Wert = null);

/// <summary>
/// Ordnet Ausgabezeilen von Streamlink 8.x ein (Logformat <see cref="StreamlinkArgumente.Logformat"/>, Stufe info).
/// Streamlink schreibt Log und Fehler auf die Standardausgabe.
/// </summary>
internal static partial class StreamlinkAusgabe
{
    public static StreamlinkZeile Einordnen(string zeile)
    {
        ArgumentNullException.ThrowIfNull(zeile);
        var text = zeile.Trim();

        if (AdressZeile().Match(text) is { Success: true } adresse)
            return new(StreamlinkZeilenArt.Adresse, text, adresse.Groups[1].Value);
        if (text.StartsWith("error: No playable streams found", StringComparison.Ordinal))
            return new(StreamlinkZeilenArt.KeineStreams, text);
        if (QualitaetFehltZeile().Match(text) is { Success: true } qualitaet)
            return new(StreamlinkZeilenArt.QualitaetFehlt, text, qualitaet.Groups[1].Value);
        if (text.StartsWith("error: ", StringComparison.Ordinal))
            return new(StreamlinkZeilenArt.Fehler, text, text["error: ".Length..].Trim());
        if (PluginFehlerZeile().Match(text) is { Success: true } plugin)
            return new(StreamlinkZeilenArt.PluginFehler, text, plugin.Groups[1].Value);
        if (WerbungZeile().IsMatch(text))
            return new(StreamlinkZeilenArt.Werbung, text);
        if (WarnZeile().IsMatch(text))
            return new(StreamlinkZeilenArt.Warnung, text);
        return new(StreamlinkZeilenArt.Sonstiges, text);
    }

    // „[cli][info]  http://127.0.0.1:47602/“ nach „Starting server, access with one of:“.
    [GeneratedRegex(@"^\[cli\]\[info\]\s+(http://127\.0\.0\.1:\d{1,5}/)$")]
    private static partial Regex AdressZeile();

    [GeneratedRegex(@"^error: The specified stream\(s\) '(.+)' could not be found")]
    private static partial Regex QualitaetFehltZeile();

    [GeneratedRegex(@"^\[plugins\.twitch\]\[(?:error|critical)\] (.+)$")]
    private static partial Regex PluginFehlerZeile();

    [GeneratedRegex(@"^\[plugins\.twitch\]\[info\] (?:Detected advertisement break|Waiting for pre-roll ads)")]
    private static partial Regex WerbungZeile();

    [GeneratedRegex(@"^\[[^\]]+\]\[(?:warning|error|critical)\] ")]
    private static partial Regex WarnZeile();
}

/// <summary>
/// Wertet die Ausgabe einer laufenden Streamlink-Sitzung aus: Adresse des Servers und, falls Streamlink aufgibt,
/// der passende <see cref="StreamlinkFehler"/>.
/// </summary>
/// <remarks>Nicht threadsicher.</remarks>
internal sealed class StreamlinkProtokoll
{
    private string? _pluginFehler;

    /// <summary>Adresse des lokalen Servers, sobald gemeldet.</summary>
    public Uri? Adresse { get; private set; }

    /// <summary>Der erste abschließende Fehler, den Streamlink gemeldet hat.</summary>
    public StreamlinkFehler? Fehler { get; private set; }

    public StreamlinkZeile Verarbeiten(string zeile)
    {
        var eingeordnet = StreamlinkAusgabe.Einordnen(zeile);
        switch (eingeordnet.Art)
        {
            case StreamlinkZeilenArt.Adresse when Adresse is null:
                Adresse = new Uri(eingeordnet.Wert!, UriKind.Absolute);
                break;
            case StreamlinkZeilenArt.PluginFehler:
                _pluginFehler = eingeordnet.Wert;
                break;
            case StreamlinkZeilenArt.KeineStreams:
                Fehler ??= _pluginFehler is null ? StreamlinkFehler.Offline(eingeordnet.Text) : StreamlinkFehler.NichtFreigegeben(_pluginFehler);
                break;
            case StreamlinkZeilenArt.QualitaetFehlt:
                Fehler ??= StreamlinkFehler.QualitaetNichtVerfuegbar(eingeordnet.Wert!, eingeordnet.Text);
                break;
            case StreamlinkZeilenArt.Fehler:
                Fehler ??= StreamlinkFehler.Abgebrochen(eingeordnet.Wert);
                break;
        }

        return eingeordnet;
    }

    /// <summary>Der Fehler, mit dem eine Sitzung endete, die nie bereit war oder unterwegs abbrach.</summary>
    public StreamlinkFehler FehlerBeimEnde(int exitCode) =>
        Fehler ?? StreamlinkFehler.Abgebrochen(_pluginFehler, exitCode);
}
