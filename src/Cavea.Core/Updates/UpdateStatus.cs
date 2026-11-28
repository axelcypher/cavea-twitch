using Cavea.Core.Einstellungen;

namespace Cavea.Core.Updates;

/// <summary>Ein erwartbarer Fehler beim Prüfen oder Installieren; die Meldung ist für Nutzer gedacht.</summary>
public sealed class UpdateFehler : Exception
{
    public UpdateFehler()
    {
    }

    public UpdateFehler(string message)
        : base(message)
    {
    }

    public UpdateFehler(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Was der Updater gerade tut.</summary>
public enum UpdateTaetigkeit
{
    /// <summary>Nichts (wartet auf die nächste Prüfung).</summary>
    Ruht,

    /// <summary>Fragt GitHub nach den Releases.</summary>
    Prueft,

    /// <summary>Fragt den Nutzer, ob installiert werden soll (der Dialog ist offen).</summary>
    Fragt,

    /// <summary>Lädt und prüft den Installer.</summary>
    Laedt,

    /// <summary>Der Installer läuft (er beendet Cavea und startet es danach wieder).</summary>
    Installiert,
}

/// <summary>Was der Nutzer im Bestätigungsdialog gewählt hat.</summary>
public enum UpdateWahl
{
    /// <summary>Jetzt laden und installieren.</summary>
    Installieren,

    /// <summary>Die Release-Seite öffnen (eine Kopie, die nicht per Installer installiert ist).</summary>
    SeiteOeffnen,

    /// <summary>Nicht jetzt.</summary>
    Spaeter,
}

/// <summary>Was der Updater der Oberfläche meldet.</summary>
/// <param name="Verfuegbar">Die angebotene Version; null: keine (mehr).</param>
/// <param name="Ankuendigen">Gerade zum ersten Mal gefunden: einmal deutlich darauf hinweisen.</param>
public sealed record UpdateHinweis(string? Verfuegbar, bool Ankuendigen);

/// <summary>Die Einstellungen der Updates.</summary>
/// <param name="Aktiv">Automatisch prüfen; „Jetzt prüfen“ geht immer.</param>
/// <param name="Kanal">Welche Releases angeboten werden.</param>
/// <param name="IntervallStunden">Stunden zwischen zwei Prüfungen (1 bis 720).</param>
public sealed record UpdateKonfiguration(bool Aktiv, UpdateKanal Kanal, int IntervallStunden)
{
    /// <summary>Standard: an, nur Releases, alle 6 Stunden.</summary>
    public static UpdateKonfiguration Standard { get; } = new(true, UpdateKanal.Stabil, 6);

    /// <summary>Der Abstand der Prüfungen, auf den erlaubten Bereich beschnitten.</summary>
    public TimeSpan Intervall => UpdateQuelle.Intervall(IntervallStunden);

    /// <summary>Die Update-Einstellungen aus den gespeicherten Einstellungen.</summary>
    public static UpdateKonfiguration Aus(Einstellungen.Einstellungen e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new(e.UpdatesAktiv, e.UpdateKanal, e.UpdateIntervallStunden);
    }
}

/// <summary>Der Zustand der Updates für die Oberfläche.</summary>
public sealed record UpdateStatus
{
    /// <summary>Die laufende Version.</summary>
    public string Aktuell { get; init; } = string.Empty;

    /// <summary>Ob automatisch geprüft wird.</summary>
    public bool Aktiv { get; init; }

    public UpdateKanal Kanal { get; init; }

    public int IntervallStunden { get; init; }

    public UpdateTaetigkeit Taetigkeit { get; init; }

    /// <summary>Das neueste Release, das neuer ist als die laufende Version (aus der letzten erfolgreichen Prüfung).</summary>
    public UpdateRelease? Verfuegbar { get; init; }

    /// <summary>Wann die letzte Prüfung gelang.</summary>
    public DateTimeOffset? LetztePruefung { get; init; }

    /// <summary>Wann die nächste automatische Prüfung fällig ist (null, solange sie aus sind).</summary>
    public DateTimeOffset? NaechstePruefung { get; init; }

    /// <summary>Warum die letzte Prüfung scheiterte (die nächste erfolgreiche löscht es).</summary>
    public string? LetzterFehler { get; init; }

    /// <summary>Warum die letzte Installation scheiterte oder abgebrochen wurde.</summary>
    public string? InstallFehler { get; init; }

    /// <summary>Bisher geladene Bytes des Installers.</summary>
    public long Geladen { get; init; }

    /// <summary>Die Größe des Installers, sobald bekannt.</summary>
    public long? Gesamt { get; init; }

    /// <summary>Ob diese Kopie per Installer installiert ist (nur dann installiert Cavea ein Update selbst).</summary>
    public bool Installierbar { get; init; }

    /// <summary>Ob die letzte Prüfung ein Token aus der Anmeldeinformationsverwaltung nutzte; null vor der ersten.</summary>
    public bool? TokenGenutzt { get; init; }

    /// <summary>Abgeschlossene Prüfungen seit dem Start (erfolgreich oder nicht).</summary>
    public int Pruefungen { get; init; }

    /// <summary>Abgeschlossene Installationsanfragen seit dem Start (installiert, gescheitert, abgebrochen oder abgelehnt).</summary>
    public int Installationen { get; init; }

    /// <summary>Die Webseite der Releases.</summary>
    public string ReleaseSeite { get; init; } = UpdateQuelle.ReleaseSeite;
}
