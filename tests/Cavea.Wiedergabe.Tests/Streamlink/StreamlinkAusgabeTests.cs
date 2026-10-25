using Cavea.Wiedergabe.Streamlink;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Streamlink;

/// <summary>Grundlage sind echte Mitschnitte von Streamlink 8.6.2 (Testdaten), aufgenommen mit den Argumenten der App.</summary>
public sealed class StreamlinkAusgabeTests
{
    [Theory]
    [InlineData("[cli][info]  http://127.0.0.1:24852/", nameof(StreamlinkZeilenArt.Adresse), "http://127.0.0.1:24852/")]
    [InlineData("[cli][info] Starting server, access with one of:", nameof(StreamlinkZeilenArt.Sonstiges), null)]
    [InlineData("error: No playable streams found on this URL: https://www.twitch.tv/x", nameof(StreamlinkZeilenArt.KeineStreams), null)]
    [InlineData("error: The specified stream(s) '4k' could not be found.", nameof(StreamlinkZeilenArt.QualitaetFehlt), "4k")]
    [InlineData("error: Could not open stream: Unable to open URL", nameof(StreamlinkZeilenArt.Fehler), "Could not open stream: Unable to open URL")]
    [InlineData("[plugins.twitch][error] Unauthorized: The channel is geo-restricted", nameof(StreamlinkZeilenArt.PluginFehler), "Unauthorized: The channel is geo-restricted")]
    [InlineData("[plugins.twitch][info] Detected advertisement break of 90 seconds", nameof(StreamlinkZeilenArt.Werbung), null)]
    [InlineData("[plugins.twitch][info] Waiting for pre-roll ads to finish, be patient", nameof(StreamlinkZeilenArt.Werbung), null)]
    [InlineData("[stream.hls][warning] Failed to reload playlist", nameof(StreamlinkZeilenArt.Warnung), null)]
    [InlineData("[cli][error] Try 1/1: Could not open stream", nameof(StreamlinkZeilenArt.Warnung), null)]
    [InlineData("[cli][info]  http://0.0.0.0:24852/", nameof(StreamlinkZeilenArt.Sonstiges), null)]
    [InlineData("", nameof(StreamlinkZeilenArt.Sonstiges), null)]
    public void Zeilen_werden_eingeordnet(string zeile, string art, string? wert)
    {
        var eingeordnet = StreamlinkAusgabe.Einordnen(zeile);

        Assert.Equal(Enum.Parse<StreamlinkZeilenArt>(art), eingeordnet.Art);
        Assert.Equal(wert, eingeordnet.Wert);
    }

    [Fact]
    public void Mitschnitt_bereit_liefert_die_Adresse_ohne_Fehler()
    {
        var protokoll = Abspielen("streamlink-8.6.2-bereit.txt");

        Assert.Equal(new Uri("http://127.0.0.1:24852/"), protokoll.Adresse);
        Assert.Null(protokoll.Fehler);
    }

    [Fact]
    public void Mitschnitt_offline_ergibt_Offline()
    {
        var protokoll = Abspielen("streamlink-8.6.2-offline.txt");

        Assert.Null(protokoll.Adresse);
        Assert.Equal(StreamlinkFehlerArt.Offline, protokoll.Fehler?.Art);
        Assert.False(protokoll.Fehler!.NeustartSinnvoll);
        Assert.Equal(StreamlinkFehlerArt.Offline, protokoll.FehlerBeimEnde(1).Art);
    }

    [Fact]
    public void Mitschnitt_fehlende_Qualitaet_nennt_die_Qualitaet()
    {
        var protokoll = Abspielen("streamlink-8.6.2-qualitaet-fehlt.txt");

        Assert.Equal(StreamlinkFehlerArt.QualitaetNichtVerfuegbar, protokoll.Fehler?.Art);
        Assert.Equal("Die Qualität „4k“ bietet dieser Stream nicht an.", protokoll.Fehler!.Message);
    }

    [Fact]
    public void Pluginfehler_vor_keinen_Streams_ist_nicht_offline()
    {
        var protokoll = new StreamlinkProtokoll();
        protokoll.Verarbeiten("[plugins.twitch][error] Unauthorized: The channel is geo-restricted");
        protokoll.Verarbeiten("error: No playable streams found on this URL: https://www.twitch.tv/x");

        Assert.Equal(StreamlinkFehlerArt.NichtFreigegeben, protokoll.Fehler?.Art);
        Assert.Contains("geo-restricted", protokoll.Fehler!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Erste_Fehlerzeile_gewinnt()
    {
        var protokoll = new StreamlinkProtokoll();
        protokoll.Verarbeiten("error: The specified stream(s) '4k' could not be found.");
        protokoll.Verarbeiten("error: etwas anderes");

        Assert.Equal(StreamlinkFehlerArt.QualitaetNichtVerfuegbar, protokoll.Fehler?.Art);
    }

    [Fact]
    public void Ende_ohne_Meldung_nennt_den_Exit_Code()
    {
        var fehler = new StreamlinkProtokoll().FehlerBeimEnde(3);

        Assert.Equal(StreamlinkFehlerArt.Abgebrochen, fehler.Art);
        Assert.True(fehler.NeustartSinnvoll);
        Assert.Equal("Streamlink wurde unerwartet beendet (Code 3).", fehler.Message);
    }

    [Fact]
    public void Nur_die_erste_Adresse_zaehlt()
    {
        var protokoll = new StreamlinkProtokoll();
        protokoll.Verarbeiten("[cli][info]  http://127.0.0.1:1111/");
        protokoll.Verarbeiten("[cli][info]  http://127.0.0.1:2222/");

        Assert.Equal(new Uri("http://127.0.0.1:1111/"), protokoll.Adresse);
    }

    private static StreamlinkProtokoll Abspielen(string datei)
    {
        var protokoll = new StreamlinkProtokoll();
        foreach (var zeile in File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Testdaten", datei)))
            protokoll.Verarbeiten(zeile);
        return protokoll;
    }
}
