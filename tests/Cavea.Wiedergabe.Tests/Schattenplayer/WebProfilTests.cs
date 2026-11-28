using System.Windows.Threading;
using Cavea.Core.Ablage;
using Cavea.Wiedergabe.Schattenplayer;
using Cavea.Wiedergabe.Tests.Hilfen;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Schattenplayer;

/// <summary>Bindung an den UI-Thread und Freigabe; ohne WebView2 zu starten (die Prüfungen greifen vorher).</summary>
public sealed class WebProfilTests
{
    private static readonly TimeSpan Frist = TimeSpan.FromSeconds(30);
    private static readonly CaveaPfade Pfade = new(Path.Combine(Path.GetTempPath(), "cavea-tests", "d"), Path.Combine(Path.GetTempPath(), "cavea-tests", "l"));

    [Fact]
    public void Ordner_ist_der_WebView2_Ordner_der_Ablage()
    {
        StaThread.Ausfuehren(
            async () =>
            {
                await using var profil = Profil();

                Assert.Equal(Pfade.WebView2Ordner, profil.Ordner);
            },
            Frist);
    }

    [Fact]
    public void Zugriff_von_einem_anderen_Thread_wirft_mit_klarer_Meldung()
    {
        StaThread.Ausfuehren(
            async () =>
            {
                await using var profil = Profil();

                var umgebung = await Task.Run(async () => await Record.ExceptionAsync(profil.UmgebungAsync));
                var anmeldung = await Task.Run(async () => await Record.ExceptionAsync(profil.IstBeiTwitchAngemeldetAsync));

                Assert.Contains("nur auf dem UI-Thread", Assert.IsType<InvalidOperationException>(umgebung).Message, StringComparison.Ordinal);
                Assert.IsType<InvalidOperationException>(anmeldung);
            },
            Frist);
    }

    [Fact]
    public void Nach_der_Freigabe_werfen_die_Methoden()
    {
        StaThread.Ausfuehren(
            async () =>
            {
                var profil = Profil();

                await profil.DisposeAsync();

                await Assert.ThrowsAsync<ObjectDisposedException>(profil.UmgebungAsync);
                await Assert.ThrowsAsync<ObjectDisposedException>(profil.IstBeiTwitchAngemeldetAsync);
            },
            Frist);
    }

    [Fact]
    public void Freigabe_ist_mehrfach_und_von_anderen_Threads_moeglich()
    {
        StaThread.Ausfuehren(
            async () =>
            {
                var profil = Profil();

                await Task.Run(async () => await profil.DisposeAsync());
                await profil.DisposeAsync();
                await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () => await profil.DisposeAsync())));
            },
            Frist);
    }

    [Fact]
    public async Task Freigabe_nach_dem_Ende_des_UI_Threads_wirft_nicht()
    {
        WebProfil? profil = null;
        StaThread.Ausfuehren(
            () =>
            {
                profil = Profil();
                return Task.CompletedTask;
            },
            Frist);

        await profil!.DisposeAsync();
        await profil.DisposeAsync();
    }

    [Theory]
    [InlineData("--autoplay-policy=no-user-gesture-required")]
    [InlineData("--disable-background-timer-throttling")]
    [InlineData("--disable-backgrounding-occluded-windows")]
    [InlineData("--disable-renderer-backgrounding")]
    public void Browserargumente_schalten_die_Hintergrund_Drosselung_ab(string schalter)
    {
        Assert.Contains(schalter, WebProfil.Browserargumente.Split(' '));
    }

    [Fact]
    public void Browserargumente_schalten_Verdeckungserkennung_und_Video_Drosselung_ab()
    {
        var abgeschaltet = WebProfil.Browserargumente.Split(' ')
            .Single(s => s.StartsWith("--disable-features=", StringComparison.Ordinal))["--disable-features=".Length..]
            .Split(',');

        Assert.Contains("CalculateNativeWinOcclusion", abgeschaltet);
        Assert.Contains("IntensiveWakeUpThrottling", abgeschaltet);
        Assert.Contains("BackgroundVideoTrackOptimization", abgeschaltet);
        Assert.Contains("BackgroundVideoPauseOptimization", abgeschaltet);
    }

    private static WebProfil Profil() => new(Pfade, NullLogger<WebProfil>.Instance, Dispatcher.CurrentDispatcher);
}
