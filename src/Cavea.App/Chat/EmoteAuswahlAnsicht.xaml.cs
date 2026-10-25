using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Cavea.App.Chat;

/// <summary>Popup-Inhalt der Emote-Auswahl; das Suchfeld bekommt beim Öffnen den Fokus.</summary>
public partial class EmoteAuswahlAnsicht : UserControl
{
    /// <summary>Erzeugt die Ansicht.</summary>
    public EmoteAuswahlAnsicht()
    {
        InitializeComponent();
        IsVisibleChanged += BeiSichtbarkeit;
    }

    private void BeiSichtbarkeit(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Suche.Focus());
    }
}
