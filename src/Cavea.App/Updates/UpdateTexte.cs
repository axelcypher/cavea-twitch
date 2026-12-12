using Cavea.App.Infrastruktur;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Updates;

namespace Cavea.App.Updates;

/// <summary>Die Texte der Update-Anzeigen (Einstellungen, Hauptfenster), ohne Fenster testbar.</summary>
public static class UpdateTexte
{
    /// <summary>Der Befehl, der das Token anlegt (das Token selbst steht nie in Cavea).</summary>
    public const string CmdkeyBefehl = "cmdkey /generic:" + UpdateQuelle.TokenZiel + " /user:" + Cavea.Core.Anmeldedaten.IAnmeldedatenSchreiber.Benutzer + " /pass";

    /// <summary>Die Zeile zur installierten Version: <c>Installiert: Cavea X.Y.Z (build N)</c>, ohne Buildnummer nur die Version.</summary>
    /// <param name="aktuell">Die laufende Version als SemVer.</param>
    /// <param name="build">Die Buildnummer (<see cref="AppVersion.Build"/>); 0 bei einem lokalen Build.</param>
    public static string Installiert(string aktuell, int build) => $"Installiert: Cavea {AppVersion.Anzeigen(aktuell, build)}";

    /// <summary>Die Zeile zur gefundenen Version (oder warum keine angezeigt wird).</summary>
    public static string Verfuegbar(UpdateStatus s, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(zone);
        return (s.Verfuegbar, s.LetztePruefung) switch
        {
            ({ } r, _) => $"Cavea {r.Version}{(r.Vorabversion ? " (Vorabversion)" : string.Empty)} ist verfügbar.",
            (null, { } t) => $"Cavea ist aktuell (geprüft {Zeit(t, zone)}).",
            _ when s.Taetigkeit == UpdateTaetigkeit.Prueft => "Suche nach einer neuen Version …",
            _ => "Noch nicht geprüft.",
        };
    }

    /// <summary>Was der Updater gerade tut, wenn es eine Zeile wert ist.</summary>
    public static string? Taetigkeit(UpdateStatus s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.Taetigkeit switch
        {
            UpdateTaetigkeit.Prueft => "Suche nach einer neuen Version …",
            UpdateTaetigkeit.Fragt => "Der Update-Dialog ist offen.",
            UpdateTaetigkeit.Laedt => s.Gesamt is { } gesamt
                ? $"Lade … {UpdateQuelle.MiB(s.Geladen)} von {UpdateQuelle.MiB(gesamt)} MiB"
                : $"Lade … {UpdateQuelle.MiB(s.Geladen)} MiB",
            UpdateTaetigkeit.Installiert => "Der Installer läuft; er schließt Cavea und startet es danach wieder.",
            _ => null,
        };
    }

    /// <summary>Die Zeile zum Zugang (ob ein Token genutzt wird, nie das Token selbst).</summary>
    public static string Zugang(UpdateStatus s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.TokenGenutzt switch
        {
            true => $"Zugang: Token aus dem Windows-Tresor („{UpdateQuelle.TokenZiel}“).",
            false => "Zugang: kein Token. " + Zugangstexte.Fehlt(UpdateQuelle.TokenZiel, Zugangstabelle.UpdateTokenQuelle.Anzeige)
                + " Ein Fine-grained Token mit „Contents: Read“ genügt; von Hand geht es auch mit diesem Befehl:",
            null => $"Zugang: Das Token aus „{UpdateQuelle.TokenZiel}“ wird bei jeder Prüfung gelesen.",
        };
    }

    /// <summary>Die Beschriftung des Knopfs zum Installieren (bzw. zur Release-Seite bei einer Kopie ohne Installer).</summary>
    public static string Installieren(UpdateStatus s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.Verfuegbar is not { } r ? string.Empty
            : s.Installierbar ? $"{r.Version} installieren …"
            : $"{r.Version} herunterladen …";
    }

    /// <summary>Fortschritt beim Laden in Prozent; null, solange er unbekannt ist.</summary>
    public static double? Fortschritt(UpdateStatus s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.Taetigkeit == UpdateTaetigkeit.Laedt && s.Gesamt is > 0 ? Math.Clamp(100.0 * s.Geladen / s.Gesamt.Value, 0, 100) : null;
    }

    private static string Zeit(DateTimeOffset zeit, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(zeit, zone).ToString("dd.MM.yyyy, HH:mm", Anzeige.Kultur);
}
