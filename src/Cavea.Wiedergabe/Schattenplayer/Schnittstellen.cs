using Cavea.Core.Kanaele;
using Cavea.Core.Tracking;
using Microsoft.Web.WebView2.Core;

namespace Cavea.Wiedergabe.Schattenplayer;

/// <summary>
/// Gemeinsames WebView2-Profil der App: Schattenplayer, Web-Anmeldung bei twitch.tv und das Kanalpunkte-Popout
/// teilen sich Cookies und Browserprozesse.
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden.</remarks>
public interface IWebProfil
{
    string Ordner { get; }

    Task<CoreWebView2Environment> UmgebungAsync();

    /// <summary>Ob im Profil ein twitch.tv-Login besteht (Cookie „auth-token“).</summary>
    Task<bool> IstBeiTwitchAngemeldetAsync();
}

public enum SchattenplayerZustand
{
    Startet,

    /// <summary>Twitch meldet regelmäßig minute-watched.</summary>
    Zaehlt,

    /// <summary>Seite geladen, aber seit über zwei Minuten kein minute-watched.</summary>
    ZaehltNicht,

    Fehler,
}

/// <summary>Zustand eines laufenden Schattenplayers für die Anzeige.</summary>
/// <param name="Platz">1 oder 2.</param>
/// <param name="MinutenGezaehlt">minute-watched-Ereignisse seit dem Start dieses Schattenplayers.</param>
public sealed record SchattenplayerStatus(
    Kanal Kanal,
    int Platz,
    SchattenplayerZustand Zustand,
    int MinutenGezaehlt,
    DateTimeOffset? LetzteMinute,
    string? Fehlermeldung);

/// <summary>
/// Hält für jeden Tracking-Platz einen Schattenplayer (unsichtbare, stumme Twitch-Kanalseite in 160p mit
/// eingeklapptem Chat, siehe ADR 0002) und gleicht ihn mit der jeweils neuesten Zuteilung ab.
/// </summary>
/// <remarks>
/// Nur auf dem UI-Thread verwenden. Zuteilungen werden entprellt angewendet, damit schnelles Tab-Wechseln
/// keine Schattenplayer neu startet; ein Kanal, der nur den Platz wechselt, läuft weiter.
/// </remarks>
public interface ISchattenplayerVerwaltung : IAsyncDisposable
{
    IReadOnlyList<SchattenplayerStatus> Status { get; }

    event EventHandler? StatusGeaendert;

    /// <summary>Schaltet alle Schattenplayer ab bzw. wieder ein.</summary>
    bool Aktiv { get; set; }

    /// <param name="kanaele">Kanal-Objekte für die IDs der Zuteilung.</param>
    void Anwenden(TrackingZuteilung zuteilung, IReadOnlyDictionary<string, Kanal> kanaele);
}
