using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Cavea.App.Gemeinsam;

/// <summary>Platzhaltertext für leere Eingabefelder; wird im TextBox-Stil angezeigt.</summary>
public static class Eingabehinweis
{
    /// <summary>Abhängigkeitseigenschaft für den Platzhaltertext.</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(Eingabehinweis), new PropertyMetadata(null));

    /// <summary>Liest den Platzhaltertext des Eingabefelds.</summary>
    public static string? GetText(DependencyObject element) => (string?)element.GetValue(TextProperty);

    /// <summary>Setzt den Platzhaltertext des Eingabefelds.</summary>
    public static void SetText(DependencyObject element, string? wert) => element.SetValue(TextProperty, wert);
}

/// <summary>
/// Fokus auf Anforderung des ViewModels: Ändert sich der gebundene Zähler, bekommt das Element den Fokus;
/// bei Textfeldern steht die Einfügemarke danach am Ende.
/// </summary>
public static class FokusAnfrage
{
    /// <summary>Abhängigkeitseigenschaft für den Zähler für Fokusanforderungen.</summary>
    public static readonly DependencyProperty AusloeserProperty = DependencyProperty.RegisterAttached(
        "Ausloeser", typeof(int), typeof(FokusAnfrage), new PropertyMetadata(0, BeiAusloeser));

    /// <summary>Liest den Zähler für Fokusanforderungen.</summary>
    public static int GetAusloeser(DependencyObject element) => (int)element.GetValue(AusloeserProperty);

    /// <summary>Setzt den Zähler zum Anfordern des Eingabefokus.</summary>
    public static void SetAusloeser(DependencyObject element, int wert) => element.SetValue(AusloeserProperty, wert);

    private static void BeiAusloeser(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element || (int)e.NewValue == 0)
            return;

        // Erst nach dem Schließen von Menüs und Popups fokussieren, sonst holen sie sich den Fokus zurück.
        element.Dispatcher.BeginInvoke(() =>
        {
            if (!element.IsVisible || !element.IsEnabled)
                return;
            element.Focus();
            Keyboard.Focus(element);
            if (element is TextBox textfeld)
                textfeld.CaretIndex = textfeld.Text.Length;
        }, System.Windows.Threading.DispatcherPriority.Input);
    }
}
