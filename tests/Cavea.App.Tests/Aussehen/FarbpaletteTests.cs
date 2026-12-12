using System.Windows;
using System.Windows.Media;
using Cavea.App.Tests.Hilfen;
using Cavea.App.Themen;

namespace Cavea.App.Tests.Aussehen;

/// <summary>
/// Die deckenden Farben in <see cref="Farbpalette"/> entsprechen den durchscheinenden Pinseln aus Farben.xaml,
/// gemischt über den Fensterhintergrund.
/// </summary>
[Collection(WpfSammlung.Name)]
public sealed class FarbpaletteTests
{
    public static TheoryData<string, string> Paare => new()
    {
        { "Hintergrund.Fenster", nameof(Farbpalette.Fenster) },
        { "Hintergrund.Flaeche", nameof(Farbpalette.Flaeche) },
        { "Hintergrund.Schwebe", nameof(Farbpalette.Schwebe) },
        { "Rand", nameof(Farbpalette.Rand) },
        { "Text.Schwach", nameof(Farbpalette.TextSchwach) },
        { "Chat.Hervorhebung", nameof(Farbpalette.ChatHervorhebung) },
        { "Chat.Punkte", nameof(Farbpalette.ChatPunkte) },
        { "Chat.Hinweis", nameof(Farbpalette.ChatHinweis) },
        { "Erfolg.Flaeche", nameof(Farbpalette.ErfolgFlaeche) },
        { "Fehler.Flaeche", nameof(Farbpalette.FehlerFlaeche) },
    };

    [Theory]
    [MemberData(nameof(Paare))]
    public void Deckende_Entsprechung_ist_die_Mischung_ueber_dem_Fenster(string pinsel, string farbe)
    {
        var durchscheinend = WpfTestThread.Ausfuehren(() => ((SolidColorBrush)Application.Current.FindResource(pinsel)).Color);
        var erwartet = (Color)typeof(Farbpalette).GetField(farbe)!.GetValue(null)!;

        var gemischt = Farbpalette.Mischen(durchscheinend, Farbpalette.Fenster);

        Assert.Equal(255, gemischt.A);
        Assert.InRange(Math.Abs(gemischt.R - erwartet.R), 0, 1);
        Assert.InRange(Math.Abs(gemischt.G - erwartet.G), 0, 1);
        Assert.InRange(Math.Abs(gemischt.B - erwartet.B), 0, 1);
    }

    [Fact]
    public void Mischen_rechnet_mit_der_Deckkraft_der_oberen_Farbe()
    {
        var unten = Color.FromRgb(0x16, 0x16, 0x16);

        Assert.Equal(Color.FromRgb(0xFF, 0x00, 0x00), Farbpalette.Mischen(Color.FromArgb(0xFF, 0xFF, 0x00, 0x00), unten));
        Assert.Equal(unten, Farbpalette.Mischen(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), unten));
        Assert.Equal(Color.FromRgb(0x8B, 0x8B, 0x8B), Farbpalette.Mischen(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF), unten));
    }
}
