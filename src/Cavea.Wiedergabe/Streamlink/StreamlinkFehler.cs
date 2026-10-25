namespace Cavea.Wiedergabe.Streamlink;

internal enum StreamlinkFehlerArt
{
    /// <summary>„No playable streams found“: Der Kanal sendet nicht (oder existiert nicht).</summary>
    Offline,

    /// <summary>Die gewünschte Qualität gibt es bei diesem Stream nicht.</summary>
    QualitaetNichtVerfuegbar,

    /// <summary>streamlink.exe ist weder eingestellt noch im PATH zu finden.</summary>
    NichtGefunden,

    /// <summary>Twitch verweigert den Stream (etwa Region oder Abonnement).</summary>
    NichtFreigegeben,

    /// <summary>Streamlink hat nicht rechtzeitig einen Server gemeldet.</summary>
    Zeitueberschreitung,

    /// <summary>Streamlink hat sich mit einem anderen Fehler beendet.</summary>
    Abgebrochen,
}

/// <summary>Ein erwartbarer Streamlink-Fehler; <see cref="Exception.Message"/> ist deutsch und für Nutzer formuliert.</summary>
internal sealed class StreamlinkFehler : Exception
{
    private StreamlinkFehler(StreamlinkFehlerArt art, string meldung, string? detail)
        : base(meldung)
    {
        Art = art;
        Detail = detail;
    }

    public StreamlinkFehlerArt Art { get; }

    /// <summary>Originaltext von Streamlink (englisch) für das Log.</summary>
    public string? Detail { get; }

    /// <summary>Ob ein späterer neuer Versuch helfen kann.</summary>
    public bool NeustartSinnvoll => Art is StreamlinkFehlerArt.Zeitueberschreitung or StreamlinkFehlerArt.Abgebrochen;

    public static StreamlinkFehler Offline(string? detail = null) =>
        new(StreamlinkFehlerArt.Offline, "Der Kanal sendet gerade nicht.", detail);

    public static StreamlinkFehler QualitaetNichtVerfuegbar(string qualitaet, string? detail = null) =>
        new(StreamlinkFehlerArt.QualitaetNichtVerfuegbar, $"Die Qualität „{qualitaet}“ bietet dieser Stream nicht an.", detail);

    public static StreamlinkFehler NichtGefunden(string eingestellt) =>
        new(
            StreamlinkFehlerArt.NichtGefunden,
            $"Streamlink wurde nicht gefunden („{eingestellt}“). Installiere Streamlink (https://streamlink.github.io) " +
            "oder trage in den Einstellungen den Pfad zu streamlink.exe ein.",
            null);

    public static StreamlinkFehler NichtFreigegeben(string detail) =>
        new(StreamlinkFehlerArt.NichtFreigegeben, $"Twitch gibt diesen Stream nicht frei ({detail}).", detail);

    public static StreamlinkFehler Zeitueberschreitung() =>
        new(StreamlinkFehlerArt.Zeitueberschreitung, "Streamlink hat den Stream nicht rechtzeitig bereitgestellt.", null);

    public static StreamlinkFehler Abgebrochen(string? detail, int? exitCode = null) =>
        new(
            StreamlinkFehlerArt.Abgebrochen,
            detail is not null ? $"Streamlink meldet einen Fehler: {detail}"
            : exitCode is { } code ? $"Streamlink wurde unerwartet beendet (Code {code})."
            : "Streamlink wurde unerwartet beendet.",
            detail);
}
