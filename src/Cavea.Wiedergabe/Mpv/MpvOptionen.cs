using System.Globalization;
using Cavea.Core.Einstellungen;

namespace Cavea.Wiedergabe.Mpv;

/// <summary>Optionen und Tastenbelegungen, mit denen Cavea mpv startet.</summary>
internal static class MpvOptionen
{
    /// <summary><c>script-message</c>, die mpv bei einem Klick ins Bild schickt.</summary>
    public const string KlickNachricht = "cavea-klick";

    /// <summary><c>script-message</c>, die mpv bei einem Doppelklick ins Bild schickt.</summary>
    public const string DoppelklickNachricht = "cavea-doppelklick";

    /// <summary>
    /// Optionen in der Reihenfolge, in der sie zu setzen sind (ein Profil zuerst, damit spätere Werte es übersteuern).
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Erstellen(nint fensterhandle, MpvStart start)
    {
        ArgumentNullException.ThrowIfNull(start);
        var optionen = new List<KeyValuePair<string, string>>
        {
            new("wid", ((long)fensterhandle).ToString(CultureInfo.InvariantCulture)),

            // Eingebettet und vorhersehbar: keine Nutzerkonfiguration, keine Skripte, keine eigene Bedienung.
            new("config", "no"),
            new("load-scripts", "no"),
            new("ytdl", "no"),
            new("terminal", "no"),
            new("osc", "no"),
            new("input-default-bindings", "no"),
            new("input-vo-keyboard", "no"),

            // Der Kern bleibt zwischen zwei Streams bestehen, das Bild ebenso (kein Flackern beim Neustart).
            new("idle", "yes"),
            new("force-window", "yes"),
            new("keep-open", "no"),

            new("vo", "gpu-next"),
            new("hwdec", "auto-safe"),
            new("audio-client-name", "Cavea"),
            new("volume-max", "100"),
            new("volume", Lautstaerke.Begrenzen(start.Lautstaerke).ToString(CultureInfo.InvariantCulture)),
            new("mute", start.Stumm ? "yes" : "no"),
            new("vid", Videospur(start.Sichtbar)),

            // Live-Stream von Streamlink über 127.0.0.1: Zurückspulen gibt es nicht, also wenig Rückpuffer.
            new("cache", "yes"),
            new("demuxer-max-bytes", "32MiB"),
            new("demuxer-max-back-bytes", "4MiB"),

            // Während Twitch-Werbung filtert Streamlink die Segmente heraus und liefert minutenlang nichts.
            new("network-timeout", "300"),
        };

        if (start.NiedrigeLatenz)
        {
            // low-latency setzt u. a. audio-buffer=0, cache-pause=no, fflags=+nobuffer, analyzeduration=0.1 und
            // vd-lavc-threads=1. Letzteres würde Software-Dekodierung (Fallback ohne hwdec) bei 1080p60 überfordern.
            optionen.Add(new("profile", "low-latency"));
            optionen.Add(new("vd-lavc-threads", "0"));
        }

        return optionen;
    }

    /// <summary>
    /// Wert der Eigenschaft <c>vid</c>: <c>no</c> wählt die Videospur ab, sodass mpv nichts mehr dekodiert, <c>auto</c>
    /// wählt sie wieder; Ton und Verbindung zu Streamlink laufen in beiden Fällen weiter.
    /// </summary>
    public static string Videospur(bool sichtbar) => sichtbar ? "auto" : "no";

    /// <summary>
    /// Belegungen per <c>keybind</c>: mpv schluckt die Mausereignisse seines Fensters, meldet Klicks so aber als
    /// <c>MPV_EVENT_CLIENT_MESSAGE</c> zurück.
    /// </summary>
    public static IReadOnlyList<string[]> Tastenbelegungen { get; } =
    [
        ["keybind", "MBTN_LEFT", $"script-message {KlickNachricht}"],
        ["keybind", "MBTN_LEFT_DBL", $"script-message {DoppelklickNachricht}"],
    ];

    /// <summary>Eigenschaften, deren Änderungen der Player meldet (alle als Flag).</summary>
    public static IReadOnlyList<string> BeobachteteEigenschaften { get; } = ["core-idle", "paused-for-cache", "eof-reached"];
}
