using Cavea.Wiedergabe.Mpv;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Mpv;

public sealed class MpvOptionenTests
{
    [Theory]
    [InlineData("wid", "305419896")]
    [InlineData("hwdec", "auto-safe")]
    [InlineData("vo", "gpu-next")]
    [InlineData("osc", "no")]
    [InlineData("input-default-bindings", "no")]
    [InlineData("input-vo-keyboard", "no")]
    [InlineData("keep-open", "no")]
    [InlineData("idle", "yes")]
    [InlineData("config", "no")]
    [InlineData("cache", "yes")]
    [InlineData("volume", "40")]
    [InlineData("mute", "yes")]
    public void Pflichtoptionen_sind_gesetzt(string name, string wert)
    {
        var optionen = MpvOptionen.Erstellen(0x12345678, new MpvStart(NiedrigeLatenz: false, Lautstaerke: 40, Stumm: true));

        Assert.Contains(new KeyValuePair<string, string>(name, wert), optionen);
    }

    [Theory]
    [InlineData(true, "auto")]
    [InlineData(false, "no")]
    public void Unsichtbarer_Start_waehlt_die_Videospur_ab(bool sichtbar, string vid)
    {
        var optionen = MpvOptionen.Erstellen(1, new MpvStart(false, 50, false, sichtbar));

        Assert.Equal(vid, optionen.Single(o => o.Key == "vid").Value);
        Assert.Equal(vid, MpvOptionen.Videospur(sichtbar));
    }

    [Fact]
    public void Jede_Option_nur_einmal()
    {
        var optionen = MpvOptionen.Erstellen(1, new MpvStart(true, 50, false));

        Assert.Equal(optionen.Count, optionen.Select(o => o.Key).Distinct().Count());
    }

    [Fact]
    public void Niedrige_Latenz_nutzt_das_Profil_mit_mehreren_Dekodier_Threads()
    {
        var optionen = MpvOptionen.Erstellen(1, new MpvStart(NiedrigeLatenz: true, 50, false)).Select(o => o.Key).ToList();

        var profil = optionen.IndexOf("profile");
        Assert.True(profil >= 0);
        Assert.True(optionen.IndexOf("vd-lavc-threads") > profil, "vd-lavc-threads muss das Profil übersteuern.");
        Assert.Equal("low-latency", MpvOptionen.Erstellen(1, new MpvStart(true, 50, false)).Single(o => o.Key == "profile").Value);
    }

    [Fact]
    public void Ohne_niedrige_Latenz_kein_Profil()
    {
        var optionen = MpvOptionen.Erstellen(1, new MpvStart(NiedrigeLatenz: false, 50, false));

        Assert.DoesNotContain(optionen, o => o.Key is "profile" or "vd-lavc-threads");
    }

    [Theory]
    [InlineData(-5, "0")]
    [InlineData(250, "100")]
    public void Lautstaerke_wird_beschnitten(int lautstaerke, string erwartet)
    {
        var optionen = MpvOptionen.Erstellen(1, new MpvStart(false, lautstaerke, false));

        Assert.Equal(erwartet, optionen.Single(o => o.Key == "volume").Value);
    }

    [Fact]
    public void Klicks_werden_als_script_message_belegt()
    {
        Assert.Equal(
            [
                ["keybind", "MBTN_LEFT", "script-message cavea-klick"],
                ["keybind", "MBTN_LEFT_DBL", "script-message cavea-doppelklick"],
            ],
            MpvOptionen.Tastenbelegungen);
    }

    [Fact]
    public void Beobachtet_Leerlauf_Cache_und_Ende()
    {
        Assert.Equal(["core-idle", "paused-for-cache", "eof-reached"], MpvOptionen.BeobachteteEigenschaften);
    }
}
