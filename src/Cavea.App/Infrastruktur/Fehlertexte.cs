using Cavea.Core.Twitch;

namespace Cavea.App.Infrastruktur;

/// <summary>Einheitliche, nutzertaugliche Fehlertexte für erwartbare Fehler, die an Ort und Stelle angezeigt werden.</summary>
public static class Fehlertexte
{
    /// <summary>Text, wenn Twitch gar nicht antwortet (Netzwerk).</summary>
    public const string TwitchNichtErreichbar = "Twitch ist gerade nicht erreichbar.";

    /// <summary><see cref="TwitchFehler"/> bringen ihre deutsche Meldung mit; alles andere gilt als Netzwerkproblem.</summary>
    public static string Twitch(Exception fehler)
    {
        ArgumentNullException.ThrowIfNull(fehler);
        return fehler is TwitchFehler ? fehler.Message : TwitchNichtErreichbar;
    }

    /// <summary><see cref="TwitchFehler"/> bringen ihre Meldung mit; sonst „Vorgang: Meldung“.</summary>
    public static string MitVorgang(string vorgang, Exception fehler)
    {
        ArgumentNullException.ThrowIfNull(fehler);
        return fehler is TwitchFehler ? fehler.Message : $"{vorgang}: {fehler.Message}";
    }
}
