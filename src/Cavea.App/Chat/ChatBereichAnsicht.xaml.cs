using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Cavea.App.Chat;

/// <summary>
/// Chat-Bereich. Ansichtslogik: Tab-Vervollständigung in der Eingabe, Kontextmenü für die Zeile unter der Maus,
/// Andock-Menü und Fokus für Strg+L.
/// </summary>
public partial class ChatBereichAnsicht : UserControl
{
    /// <summary>Erzeugt die Ansicht.</summary>
    public ChatBereichAnsicht() => InitializeComponent();

    /// <summary>Setzt den Fokus in die Chat-Eingabe des aktiven Tabs (Strg+L).</summary>
    public bool EingabeFokussieren()
    {
        if (Suchen<TextBox>(Inhalt, t => Equals(t.Tag, "ChatEingabe")) is not { IsEnabled: true } eingabe)
            return false;
        eingabe.Focus();
        eingabe.CaretIndex = eingabe.Text.Length;
        return true;
    }

    private static T? Suchen<T>(DependencyObject wurzel, Func<T, bool> bedingung)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(wurzel); i++)
        {
            var kind = VisualTreeHelper.GetChild(wurzel, i);
            if (kind is T treffer && bedingung(treffer))
                return treffer;
            if (Suchen(kind, bedingung) is { } tiefer)
                return tiefer;
        }

        return null;
    }

    private static T? Vorfahr<T>(DependencyObject? element)
        where T : DependencyObject
    {
        while (element is not null and not T)
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        return element as T;
    }

    private void Eingabe_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Tab || (Keyboard.Modifiers & ModifierKeys.Control) != 0
            || sender is not TextBox eingabe || eingabe.DataContext is not ChatTabViewModel tab)
            return;

        // Ohne Kandidaten bleibt Tab die normale Fokus-Navigation.
        var ergebnis = tab.Vervollstaendigen(eingabe.Text, eingabe.CaretIndex, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        if (ergebnis is not { } vervollstaendigt)
            return;

        eingabe.Text = vervollstaendigt.Text;
        eingabe.CaretIndex = vervollstaendigt.Einfuegemarke;
        e.Handled = true;
    }

    private void Nachrichten_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // Das Menü gilt der Nachricht unter der Maus bzw. dem fokussierten Eintrag (Umschalt+F10).
        var element = e.OriginalSource as DependencyObject;
        var zeile = Vorfahr<ListBoxItem>(element)?.DataContext switch
        {
            NachrichtZeile nachricht => nachricht,
            HinweisZeile { Begleitnachricht: { } begleitung } => begleitung,
            _ => null,
        };

        if (zeile is null || sender is not FrameworkElement { ContextMenu: { } menue })
        {
            e.Handled = true;
            return;
        }

        menue.DataContext = zeile;
    }

    private void AndockKnopf_Click(object sender, RoutedEventArgs e)
    {
        if (AndockKnopf.ContextMenu is not { } menue)
            return;
        menue.PlacementTarget = AndockKnopf;
        menue.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menue.DataContext = DataContext;
        menue.IsOpen = true;
    }

    private void NutzerkartePopup_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;
        NutzerkartePopup.IsOpen = false;
        e.Handled = true;
    }
}
