using Cavea.Core.Ablage;
using Cavea.Core.Chat;
using Cavea.Core.Gemeinsam;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Cavea.Core.Tests.Gemeinsam;

public sealed class TwitchLoginTests
{
    [Theory]
    [InlineData("papaplatte", true)]
    [InlineData("Papa_Platte_2", true)]
    [InlineData("a", true)]
    [InlineData("abcdefghijklmnopqrstuvwxy", true)]
    [InlineData("abcdefghijklmnopqrstuvwxyz", false)]
    [InlineData("", false)]
    [InlineData("--foo", false)]
    [InlineData("papa platte", false)]
    [InlineData("papä", false)]
    [InlineData(null, false)]
    public void Erkennt_gueltige_Logins(string? login, bool gueltig) => Assert.Equal(gueltig, TwitchLogin.IstGueltig(login));

    [Fact]
    public void Normalisieren_schreibt_klein() => Assert.Equal("papaplatte", TwitchLogin.Normalisieren("PapaPlatte"));

    [Fact]
    public void Ungueltiger_Login_nennt_den_Parameter()
    {
        var kanalLogin = "--twitch-api-header";

        var fehler = Assert.Throws<ArgumentException>(() => TwitchLogin.Pruefen(kanalLogin));

        Assert.Equal(nameof(kanalLogin), fehler.ParamName);
    }
}

public sealed class TwitchSeitenTests
{
    [Fact]
    public void Kanalseite_und_Popout_sind_kleingeschrieben()
    {
        Assert.Equal("https://www.twitch.tv/papaplatte", TwitchSeiten.Kanalseite("PapaPlatte").AbsoluteUri);
        Assert.Equal("https://www.twitch.tv/popout/papaplatte/chat?popout=", TwitchSeiten.ChatPopout("PapaPlatte").AbsoluteUri);
    }

    [Fact]
    public void Kanalseite_weist_Pfadmanipulation_ab() =>
        Assert.Throws<ArgumentException>(() => TwitchSeiten.Kanalseite("../login"));

    [Theory]
    [InlineData("https://www.twitch.tv/papaplatte", true)]
    [InlineData("https://id.twitch.tv/oauth2/authorize", true)]
    [InlineData("https://twitch.tv", true)]
    [InlineData("http://www.twitch.tv/", false)]
    [InlineData("https://twitch.tv.example.com/", false)]
    [InlineData("https://nichttwitch.tv/", false)]
    public void Erkennt_Twitch_Adressen(string adresse, bool erwartet) =>
        Assert.Equal(erwartet, TwitchSeiten.IstTwitch(new Uri(adresse)));
}

public sealed class ChatRegelnTests
{
    [Fact]
    public void Zaehlt_Codepoints_statt_UTF16_Einheiten()
    {
        var emojis = string.Concat(Enumerable.Repeat("😀", 300));

        Assert.Equal(600, emojis.Length);
        Assert.Equal(300, ChatRegeln.Zeichen(emojis));
        Assert.True(ChatRegeln.IstSendbar(emojis));
    }

    [Theory]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void Grenze_liegt_bei_500_Zeichen(int laenge, bool sendbar) =>
        Assert.Equal(sendbar, ChatRegeln.IstSendbar(new string('a', laenge)));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Leere_Nachrichten_sind_nicht_sendbar(string? text) => Assert.False(ChatRegeln.IstSendbar(text));
}

public sealed class EreignisseTests
{
    [Fact]
    public void Fehlerhafter_Empfaenger_haelt_die_uebrigen_nicht_auf()
    {
        var erreicht = new List<string>();
        EventHandler? ereignis = null;
        ereignis += (_, _) => erreicht.Add("erster");
        ereignis += (_, _) => throw new InvalidOperationException("kaputt");
        ereignis += (_, _) => erreicht.Add("dritter");

        Ereignisse.Ausloesen(ereignis, this, NullLogger.Instance);

        Assert.Equal(["erster", "dritter"], erreicht);
    }

    [Fact]
    public void Typisierte_Ereignisse_bekommen_ihre_Daten()
    {
        var erhalten = 0;
        EventHandler<int>? ereignis = (_, wert) => erhalten = wert;

        Ereignisse.Ausloesen(ereignis, this, 42, NullLogger.Instance);

        Assert.Equal(42, erhalten);
    }
}

public sealed class AtomareDateiTests : IDisposable
{
    private readonly string _ordner = Path.Combine(Path.GetTempPath(), "cavea-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Schreibt_Inhalt_und_hinterlaesst_keine_temporaeren_Dateien()
    {
        var pfad = Path.Combine(_ordner, "unterordner", "daten.bin");

        await AtomareDatei.SchreibenAsync(pfad, new byte[] { 1, 2, 3 }, NullLogger.Instance, TestContext.Current.CancellationToken);
        await AtomareDatei.SchreibenAsync(pfad, new byte[] { 4, 5 }, NullLogger.Instance, TestContext.Current.CancellationToken);

        Assert.Equal(new byte[] { 4, 5 }, await File.ReadAllBytesAsync(pfad, TestContext.Current.CancellationToken));
        Assert.Equal(["daten.bin"], Directory.GetFiles(Path.GetDirectoryName(pfad)!).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Abbruch_beim_Schreiben_laesst_das_Original_unberuehrt()
    {
        var pfad = Path.Combine(_ordner, "daten.bin");
        await AtomareDatei.SchreibenAsync(pfad, new byte[] { 1 }, NullLogger.Instance, TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => AtomareDatei.SchreibenAsync(
            pfad,
            async (strom, ct) =>
            {
                await strom.WriteAsync(new byte[] { 9, 9 }, ct);
                throw new InvalidOperationException("Absturz mitten im Schreiben");
            },
            NullLogger.Instance,
            TestContext.Current.CancellationToken));

        Assert.Equal(new byte[] { 1 }, await File.ReadAllBytesAsync(pfad, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(_ordner));
    }

    public void Dispose()
    {
        if (Directory.Exists(_ordner))
            Directory.Delete(_ordner, recursive: true);
    }
}
