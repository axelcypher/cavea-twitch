using Xunit;
using Spieler = Cavea.Wiedergabe.Schattenplayer.Schattenplayer;

namespace Cavea.Wiedergabe.Tests.Schattenplayer;

/// <summary>Inhalt des Skripts, das vor jedem Seitenskript der Kanalseite läuft; ohne WebView2.</summary>
public sealed class SchattenplayerVorbereitungTests
{
    [Theory]
    [InlineData("'video-quality'")]
    [InlineData("'TwitchCache:Layout'")]
    [InlineData("isRightColumnClosedByUserAction: true")]
    public void Setzt_Qualitaet_und_eingeklappten_Chat(string teil)
    {
        Assert.Contains(teil, Spieler.Vorbereitung, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("'visibilityState', { configurable: true, get: () => 'visible' }")]
    [InlineData("'hidden', { configurable: true, get: () => false }")]
    [InlineData("addEventListener('visibilitychange', e => e.stopImmediatePropagation(), true)")]
    [InlineData("__caveaEchteSichtbarkeit")]
    public void Seite_meldet_sich_immer_sichtbar_und_merkt_sich_den_echten_Zustand(string teil)
    {
        Assert.Contains(teil, Spieler.Vorbereitung, StringComparison.Ordinal);
    }
}
