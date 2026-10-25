using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Cavea.App.Bilder;
using Cavea.App.Gemeinsam;

namespace Cavea.App.Chat;

/// <summary>
/// Setzt eine <see cref="NachrichtZeile"/> als fließenden Text: optional Zeitstempel, Badges, Name in Nutzerfarbe,
/// dann Text, Emotes (mit Nullbreiten-Überlagerungen), klickbare Erwähnungen und Links. Reine Ansichtslogik;
/// bei virtualisierten Listen wird das Element wiederverwendet und baut sich bei neuer Zeile neu auf.
/// </summary>
public sealed class ChatNachrichtText : TextBlock
{
    /// <summary>Höhe von Emotes in geräteunabhängigen Pixeln (Twitchs 1x-Größe).</summary>
    public const double EmoteHoehe = 28;

    /// <summary>Höhe von Badges.</summary>
    public const double BadgeHoehe = 18;

    /// <summary>Abhängigkeitseigenschaft für die Chatnachricht.</summary>
    public static readonly DependencyProperty ZeileProperty = DependencyProperty.Register(
        nameof(Zeile), typeof(NachrichtZeile), typeof(ChatNachrichtText), new PropertyMetadata(null, BeiNeuaufbau));

    /// <summary>Abhängigkeitseigenschaft für die Anzeige von Zeitstempeln.</summary>
    public static readonly DependencyProperty ZeitstempelAnzeigenProperty = DependencyProperty.Register(
        nameof(ZeitstempelAnzeigen), typeof(bool), typeof(ChatNachrichtText), new PropertyMetadata(true, BeiNeuaufbau));

    /// <summary>Abhängigkeitseigenschaft für den Löschzustand der Chatnachricht.</summary>
    public static readonly DependencyProperty IstGeloeschtProperty = DependencyProperty.Register(
        nameof(IstGeloescht), typeof(bool), typeof(ChatNachrichtText), new PropertyMetadata(false, BeiGeloeschtGeaendert));

    /// <summary>Initialisiert die Textdarstellung einer Chatnachricht.</summary>
    public ChatNachrichtText()
    {
        TextWrapping = TextWrapping.Wrap;
        LineStackingStrategy = LineStackingStrategy.MaxHeight;
    }

    /// <summary>Chatnachricht für die Textdarstellung.</summary>
    public NachrichtZeile? Zeile
    {
        get => (NachrichtZeile?)GetValue(ZeileProperty);
        set => SetValue(ZeileProperty, value);
    }

    /// <summary>Gibt an, ob Zeitstempel im Chat angezeigt werden.</summary>
    public bool ZeitstempelAnzeigen
    {
        get => (bool)GetValue(ZeitstempelAnzeigenProperty);
        set => SetValue(ZeitstempelAnzeigenProperty, value);
    }

    /// <summary>Gibt an, ob die Chatnachricht gelöscht wurde.</summary>
    public bool IstGeloescht
    {
        get => (bool)GetValue(IstGeloeschtProperty);
        set => SetValue(IstGeloeschtProperty, value);
    }

    private static void BeiNeuaufbau(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ChatNachrichtText)d).Aufbauen();

    private static void BeiGeloeschtGeaendert(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ChatNachrichtText)d).Durchstreichen();

    private static FrameworkElement EmoteElement(EmoteAnzeige emote)
    {
        var basis = Bild(emote.Bild, EmoteHoehe, emote.Name);
        if (emote.Ueberlagerungen.Count == 0)
        {
            basis.ToolTip = emote.Beschreibung;
            AutomationProperties.SetName(basis, emote.Name);
            return basis;
        }

        // Nullbreiten-Emotes liegen zentriert über dem Basis-Emote.
        var stapel = new Grid { ToolTip = string.Join("\n", new[] { emote.Beschreibung }.Concat(emote.Ueberlagerungen.Select(u => u.Beschreibung))) };
        AutomationProperties.SetName(stapel, string.Join(" ", new[] { emote.Name }.Concat(emote.Ueberlagerungen.Select(u => u.Name))));
        stapel.Children.Add(basis);
        foreach (var ueberlagerung in emote.Ueberlagerungen)
        {
            var bild = Bild(ueberlagerung.Bild, EmoteHoehe, null);
            bild.HorizontalAlignment = HorizontalAlignment.Center;
            bild.VerticalAlignment = VerticalAlignment.Center;
            stapel.Children.Add(bild);
        }

        return stapel;
    }

    private static BildElement Bild(BildEintrag eintrag, double hoehe, string? ersatz) => new()
    {
        Eintrag = eintrag,
        Hoehe = hoehe,
        Skalierung = 2,
        Ersatztext = ersatz,
        Margin = new Thickness(1, 0, 1, 0),
    };

    private static InlineUIContainer Eingebettet(UIElement element) => new(element) { BaselineAlignment = BaselineAlignment.Center };

    private void Aufbauen()
    {
        Inlines.Clear();
        if (Zeile is not { } zeile)
            return;

        if (ZeitstempelAnzeigen)
        {
            var zeit = new Run(zeile.Zeitstempel + " ") { FontSize = Math.Max(9, FontSize - 2) };
            zeit.SetResourceReference(TextElement.ForegroundProperty, "Text.Schwach");
            Inlines.Add(zeit);
        }

        foreach (var badge in zeile.Badges)
        {
            var bild = Bild(badge.Bild, BadgeHoehe, null);
            bild.Margin = new Thickness(0, 0, 3, 0);
            bild.ToolTip = badge.Titel;
            AutomationProperties.SetName(bild, badge.Titel);
            Inlines.Add(Eingebettet(bild));
        }

        var namensPinsel = Pinsel.Fuer(zeile.NameFarbe);
        var name = new Hyperlink(new Run(zeile.AnzeigeName))
        {
            Foreground = namensPinsel,
            FontWeight = FontWeights.Bold,
            Command = zeile.Kontext.NutzerkarteCommand,
            CommandParameter = zeile,
            Focusable = false,
        };
        AutomationProperties.SetName(name, $"Nutzerkarte von {zeile.AnzeigeName}");
        Inlines.Add(name);
        Inlines.Add(new Run(zeile.IstAktion ? " " : ": "));

        foreach (var fragment in zeile.Fragmente)
            Inlines.Add(Fragment(fragment, zeile, namensPinsel));

        Durchstreichen();
    }

    private static Inline Fragment(FragmentAnzeige fragment, NachrichtZeile zeile, Brush namensPinsel)
    {
        switch (fragment)
        {
            case TextAnzeige text when zeile.IstAktion:
                return new Run(text.Text) { Foreground = namensPinsel, FontStyle = FontStyles.Italic };

            case TextAnzeige text:
                return new Run(text.Text);

            case EmoteAnzeige emote:
                return Eingebettet(EmoteElement(emote));

            case ErwaehnungAnzeige erwaehnung:
                var erwaehnt = new Hyperlink(new Run(erwaehnung.Text))
                {
                    FontWeight = FontWeights.Bold,
                    Command = zeile.Kontext.NutzerkarteCommand,
                    CommandParameter = erwaehnung.Login,
                    Focusable = false,
                };
                erwaehnt.SetResourceReference(TextElement.ForegroundProperty, "Text");
                return erwaehnt;

            case LinkAnzeige link:
                return new Hyperlink(new Run(link.Text))
                {
                    Command = zeile.Kontext.LinkOeffnenCommand,
                    CommandParameter = link.Ziel,
                    ToolTip = link.Ziel.AbsoluteUri,
                };

            default:
                return new Run();
        }
    }

    private void Durchstreichen()
    {
        var dekoration = IstGeloescht ? System.Windows.TextDecorations.Strikethrough : null;

        void Anwenden(InlineCollection inlines)
        {
            foreach (var inline in inlines)
            {
                if (inline is Run run)
                    run.TextDecorations = dekoration;
                else if (inline is Span span)
                    Anwenden(span.Inlines);
            }
        }

        Anwenden(Inlines);
    }
}
