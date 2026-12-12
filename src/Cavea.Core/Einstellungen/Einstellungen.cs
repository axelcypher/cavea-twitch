namespace Cavea.Core.Einstellungen;

/// <summary>Die Seite, an der der Chat-Bereich am Stream sitzt.</summary>
public enum Andockseite
{
    Links,
    Rechts,
    Oben,
    Unten,
}

/// <summary>Anordnung der Kacheln im Multiview.</summary>
public enum MultiviewLayout
{
    /// <summary>Ein großer Stream, kleine Kacheln daneben; Standard.</summary>
    Fokus,

    /// <summary>Gleich große Kacheln.</summary>
    Raster,
}

/// <summary>Welche Releases die automatischen Updates anbieten.</summary>
public enum UpdateKanal
{
    /// <summary>Nur Releases; Standard.</summary>
    Stabil,

    /// <summary>Auch Vorabversionen (Release-Kandidaten wie <c>-rc.1</c>); Testbuilds sind keine Releases und kommen nie über den Updater.</summary>
    Vorabversionen,
}

/// <summary>Fensterlage beim Beenden, damit die App dort wieder aufgeht.</summary>
public sealed record Fensterlage(double Links, double Oben, double Breite, double Hoehe, bool Maximiert);

/// <summary>Alle dauerhaft gespeicherten Einstellungen. Unveränderlich; Änderungen über <see cref="IEinstellungen.AendernAsync"/>.</summary>
public sealed record Einstellungen
{
    /// <summary>Aktuelle Version des Speicherformats.</summary>
    public const int AktuelleVersion = 1;

    public int Version { get; init; } = AktuelleVersion;

    /// <summary>Client-ID der eigenen Twitch-Anwendung (öffentlicher Client mit Device-Code-Flow).</summary>
    public string? TwitchClientId { get; init; }

    /// <summary>
    /// Eigener Verweis für die Client-ID im Windows-Tresor (<c>vault:&lt;mount&gt;/&lt;pfad&gt;#&lt;FELD&gt;</c> oder
    /// <c>credman:&lt;name&gt;</c>); null heißt Standard aus <see cref="Anmeldedaten.Zugangstabelle"/>. Ein
    /// <c>credman:apps/&lt;pfad&gt;/&lt;FELD&gt;</c> nach der Namensregel gilt wie <c>vault:apps/&lt;pfad&gt;#&lt;FELD&gt;</c>
    /// (siehe <see cref="Anmeldedaten.Zugangsverweis.Lesen"/>).
    /// </summary>
    public string? TwitchClientIdVerweis { get; init; }

    /// <summary>Pfad zu streamlink.exe; ohne Pfad wird im PATH gesucht.</summary>
    public string StreamlinkPfad { get; init; } = "streamlink";

    /// <summary>Streamlink-Qualitätsangabe für neue Streams, z. B. „best“ oder „720p60,best“.</summary>
    public string Qualitaet { get; init; } = "best";

    public bool NiedrigeLatenz { get; init; } = true;

    /// <summary>Lautstärke neuer Streams, 0 bis 100.</summary>
    public int Lautstaerke { get; init; } = 80;

    /// <summary>Ob Streams, die der Autostart öffnet, stumm beginnen.</summary>
    public bool AutostartStumm { get; init; } = true;

    public Andockseite ChatAndockseite { get; init; } = Andockseite.Rechts;

    /// <summary>Breite (links/rechts) bzw. Höhe (oben/unten) des Chat-Bereichs in geräteunabhängigen Pixeln.</summary>
    public double ChatGroesse { get; init; } = 340;

    public bool ChatSichtbar { get; init; } = true;

    public MultiviewLayout StandardLayout { get; init; } = MultiviewLayout.Fokus;

    /// <summary>Ob die Kanalliste-Seitenleiste eingeklappt ist.</summary>
    public bool SeitenleisteEingeklappt { get; init; }

    /// <summary>
    /// Ob Fenster den durchscheinenden Hintergrund (Glas) bekommen, wo Windows ihn kann; aus, falls er auf einem
    /// Rechner stört. Wirkt beim nächsten Start.
    /// </summary>
    public bool DurchscheinenderHintergrund { get; init; } = true;

    /// <summary>Ob Schattenplayer überhaupt laufen.</summary>
    public bool TrackingAktiv { get; init; } = true;

    /// <summary>Ob Platz 1 standardmäßig dem Stream im Vordergrund gehört.</summary>
    public bool VordergrundPlatzAktiv { get; init; } = true;

    public bool ZeitstempelAnzeigen { get; init; } = true;

    /// <summary>Zusätzliche Wörter, die eine Chatnachricht hervorheben (der eigene Name gilt immer).</summary>
    public IReadOnlyList<string> Hervorhebungen { get; init; } = [];

    /// <summary>Maximale Zahl Nachrichten je Chat-Tab, ältere fallen heraus.</summary>
    public int ChatPuffer { get; init; } = 500;

    public Fensterlage? Fenster { get; init; }

    /// <summary>Ob Cavea die gesehenen Minuten je Kanal an Yamtrack meldet.</summary>
    public bool YamtrackAktiv { get; init; }

    /// <summary>Adresse der eigenen Yamtrack-Instanz, etwa „https://yamtrack.example.org“; das Token liegt getrennt und verschlüsselt.</summary>
    public string? YamtrackAdresse { get; init; }

    /// <summary>
    /// Eigener Verweis für die Yamtrack-Adresse im Windows-Tresor, Formen wie bei <see cref="TwitchClientIdVerweis"/>
    /// (<c>credman:apps/…</c> nach der Namensregel gilt wie <c>vault:</c>); null heißt Standard.
    /// </summary>
    public string? YamtrackAdresseVerweis { get; init; }

    /// <summary>
    /// Eigener Verweis für das Yamtrack-Token im Windows-Tresor, Formen wie bei <see cref="TwitchClientIdVerweis"/>
    /// (<c>credman:apps/…</c> nach der Namensregel gilt wie <c>vault:</c>); null heißt Standard.
    /// </summary>
    public string? YamtrackTokenVerweis { get; init; }

    /// <summary>Ob Cavea kurz nach dem Start und dann alle <see cref="UpdateIntervallStunden"/> nach einer neuen Version sucht.</summary>
    public bool UpdatesAktiv { get; init; } = true;

    /// <summary>Welche Releases angeboten werden.</summary>
    public UpdateKanal UpdateKanal { get; init; } = UpdateKanal.Stabil;

    /// <summary>Stunden zwischen zwei Prüfungen, 1 bis 720.</summary>
    public int UpdateIntervallStunden { get; init; } = 6;
}

/// <summary>Zugriff auf die aktuellen Einstellungen samt Speicherung.</summary>
/// <remarks><see cref="Geaendert"/> kann auf beliebigen Threads kommen.</remarks>
public interface IEinstellungen
{
    Einstellungen Aktuell { get; }

    event EventHandler? Geaendert;

    /// <summary>Lädt die gespeicherten Einstellungen; fehlende oder beschädigte Dateien ergeben Standardwerte.</summary>
    Task LadenAsync(CancellationToken ct);

    /// <summary>Wendet die Änderung an, speichert atomar und meldet <see cref="Geaendert"/>.</summary>
    Task AendernAsync(Func<Einstellungen, Einstellungen> aenderung, CancellationToken ct);
}
