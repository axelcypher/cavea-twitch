using System.Text;

namespace Cavea.Core.Chat;

/// <summary>Regeln für ausgehende Chatnachrichten, gemeinsam für Dienst und Oberfläche.</summary>
public static class ChatRegeln
{
    /// <summary>Höchstlänge einer Chatnachricht laut Twitch, gezählt in Unicode-Codepoints.</summary>
    public const int MaxZeichen = 500;

    /// <summary>Zählt Unicode-Codepoints, so wie Twitch die Länge misst (ein Emoji außerhalb der Basisebene zählt einfach).</summary>
    public static int Zeichen(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var anzahl = 0;
        foreach (var _ in text.EnumerateRunes())
            anzahl++;
        return anzahl;
    }

    /// <summary>Ob der Text als Nachricht gesendet werden darf: nicht leer und höchstens <see cref="MaxZeichen"/> Zeichen.</summary>
    public static bool IstSendbar(string? text) =>
        !string.IsNullOrWhiteSpace(text) && Zeichen(text) <= MaxZeichen;
}
