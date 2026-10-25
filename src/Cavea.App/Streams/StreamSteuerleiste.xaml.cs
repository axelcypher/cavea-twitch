using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Cavea.App.Streams;

/// <summary>
/// Bedienleiste unter dem Bild eines Streams. Ansichtslogik: In schmalen Kacheln öffnet „⋯“ die Aktionen, die
/// keinen Platz mehr haben, als Menü am Knopf (auch per Tastatur).
/// </summary>
public partial class StreamSteuerleiste : UserControl
{
    /// <summary>Erzeugt die Ansicht.</summary>
    public StreamSteuerleiste() => InitializeComponent();

    private void MehrKnopf_Click(object sender, RoutedEventArgs e)
    {
        if (MehrKnopf.ContextMenu is not { } menue)
            return;

        menue.DataContext = DataContext;
        menue.PlacementTarget = MehrKnopf;
        menue.Placement = PlacementMode.Bottom;
        menue.IsOpen = true;
    }
}
