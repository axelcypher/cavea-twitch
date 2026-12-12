using System.Reflection;
using System.Windows;
using Cavea.App.Tests.Hilfen;
using Cavea.App.Themen;

namespace Cavea.App.Tests.Aussehen;

/// <summary>Jedes Symbol ist lesbarer Pfad im 24er-Raster und wird als Knopfinhalt erkannt.</summary>
[Collection(WpfSammlung.Name)]
public sealed class SymboleTests
{
    public static TheoryData<string> Namen()
    {
        var daten = new TheoryData<string>();
        foreach (var feld in typeof(Symbole).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral))
            daten.Add(feld.Name);
        return daten;
    }

    [Theory]
    [MemberData(nameof(Namen))]
    public void Symbol_ist_ein_Pfad_im_Raster(string name)
    {
        var daten = (string)typeof(Symbole).GetField(name)!.GetRawConstantValue()!;

        var grenzen = WpfTestThread.Ausfuehren(() => SymbolBild.Geometrie(daten)?.Bounds);

        Assert.NotNull(grenzen);
        Assert.False(grenzen.Value.IsEmpty, $"{name} ist leer.");
        Assert.InRange(grenzen.Value.Left, 0, SymbolBild.Raster);
        Assert.InRange(grenzen.Value.Top, 0, SymbolBild.Raster);
        Assert.InRange(grenzen.Value.Right, 0, SymbolBild.Raster);
        Assert.InRange(grenzen.Value.Bottom, 0, SymbolBild.Raster);
        Assert.True(SymbolBild.IstSymbol(daten));
    }

    [Fact]
    public void Text_ist_kein_Symbol()
    {
        Assert.False(SymbolBild.IstSymbol("Senden"));
        Assert.False(SymbolBild.IstSymbol(null));
        Assert.Null(SymbolBild.Geometrie("kein Pfad"));
    }

    [Fact]
    public void Symbolknopf_zeigt_das_Symbol_als_Bild() => WpfTestThread.Ausfuehren(() =>
    {
        var knopf = new System.Windows.Controls.Button { Content = Symbole.Senden, Style = (Style)Application.Current.FindResource("SymbolKnopf") };
        var fenster = new Window { Content = knopf, Left = -20000, Top = -20000, Width = 200, Height = 200, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            fenster.Show();
            fenster.UpdateLayout();

            // Die Knopfvorlage enthält vorn ein eigenes (hier leeres) Symbolfeld; gesucht ist das Bild des Inhalts.
            var inhalt = Nachfahre<System.Windows.Controls.ContentPresenter>(knopf);
            Assert.NotNull(inhalt);
            var bild = Nachfahre<SymbolBild>(inhalt);
            Assert.NotNull(bild);
            Assert.Equal(Symbole.Senden, bild.Daten);
            Assert.Equal(16, SymbolBild.GetGroesse(bild));
        }
        finally
        {
            fenster.Close();
        }
    });

    private static T? Nachfahre<T>(DependencyObject wurzel) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(wurzel); i++)
        {
            var kind = System.Windows.Media.VisualTreeHelper.GetChild(wurzel, i);
            if (kind is T treffer)
                return treffer;
            if (Nachfahre<T>(kind) is { } tiefer)
                return tiefer;
        }

        return null;
    }
}
