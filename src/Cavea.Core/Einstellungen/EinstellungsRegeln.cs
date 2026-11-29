using Cavea.Core.Anmeldedaten;
using Microsoft.Extensions.Logging;

namespace Cavea.Core.Einstellungen;

/// <summary>
/// Gültige Wertebereiche und Formatmigration der <see cref="Einstellungen"/>. Die Lautstärke folgt dem gemeinsamen
/// Bereich <see cref="Lautstaerke"/>.
/// </summary>
internal static class EinstellungsRegeln
{
    public const int ChatPufferMin = 100;
    public const int ChatPufferMax = 5000;
    public const double ChatGroesseMin = 200;
    public const double ChatGroesseMax = 1200;

    private static readonly Einstellungen Standard = new();

    /// <summary>
    /// Zieht ältere Speicherformate auf <see cref="Einstellungen.AktuelleVersion"/> nach. Ändert sich das Format,
    /// kommt hier je alter Version ein Umbauschritt hinzu, bevor die Version angehoben wird.
    /// </summary>
    public static Einstellungen Migrieren(Einstellungen gelesen, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(gelesen);
        if (gelesen.Version == Einstellungen.AktuelleVersion)
            return gelesen;

        if (gelesen.Version > Einstellungen.AktuelleVersion)
        {
            logger.LogWarning(
                "Die Einstellungen stammen aus einer neueren Cavea-Version (Format {Version}); unbekannte Werte gehen beim nächsten Speichern verloren.",
                gelesen.Version);
        }
        else
        {
            logger.LogWarning("Ungültige Formatversion {Version} in den Einstellungen; sie werden als Format {Aktuell} gelesen.", gelesen.Version, Einstellungen.AktuelleVersion);
        }

        return gelesen with { Version = Einstellungen.AktuelleVersion };
    }

    /// <summary>
    /// Beschneidet alle Werte auf gültige Bereiche und ersetzt fehlende durch Standardwerte; ungültige Verweise auf den
    /// Windows-Tresor und Verweise genau auf den Standard (<c>vault:</c> auf den Standardpfad, <c>credman:</c> mit dem
    /// Standard-Eintrag) gelten als Standard.
    /// </summary>
    /// <returns>Dieselbe Instanz, wenn nichts zu korrigieren war.</returns>
    public static Einstellungen Begrenzen(Einstellungen e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var korrigiert = e with
        {
            TwitchClientId = string.IsNullOrWhiteSpace(e.TwitchClientId) ? null : e.TwitchClientId.Trim(),
            TwitchClientIdVerweis = Zugangsverweis.Bereinigen(e.TwitchClientIdVerweis, Zugangstabelle.TwitchClientId.Standard),
            StreamlinkPfad = TextOderStandard(e.StreamlinkPfad, Standard.StreamlinkPfad),
            Qualitaet = TextOderStandard(e.Qualitaet, Standard.Qualitaet),
            Lautstaerke = Lautstaerke.Begrenzen(e.Lautstaerke),
            ChatAndockseite = Enum.IsDefined(e.ChatAndockseite) ? e.ChatAndockseite : Standard.ChatAndockseite,
            ChatGroesse = double.IsFinite(e.ChatGroesse) ? Math.Clamp(e.ChatGroesse, ChatGroesseMin, ChatGroesseMax) : Standard.ChatGroesse,
            StandardLayout = Enum.IsDefined(e.StandardLayout) ? e.StandardLayout : Standard.StandardLayout,
            Hervorhebungen = HervorhebungenBereinigen(e.Hervorhebungen),
            ChatPuffer = Math.Clamp(e.ChatPuffer, ChatPufferMin, ChatPufferMax),
            Fenster = IstGueltig(e.Fenster) ? e.Fenster : null,
            YamtrackAdresse = string.IsNullOrWhiteSpace(e.YamtrackAdresse) ? null : e.YamtrackAdresse.Trim(),
            YamtrackAdresseVerweis = Zugangsverweis.Bereinigen(e.YamtrackAdresseVerweis, Zugangstabelle.YamtrackAdresse.Standard),
            YamtrackTokenVerweis = Zugangsverweis.Bereinigen(e.YamtrackTokenVerweis, Zugangstabelle.YamtrackToken.Standard),
            UpdateKanal = Enum.IsDefined(e.UpdateKanal) ? e.UpdateKanal : Standard.UpdateKanal,
            UpdateIntervallStunden = Math.Clamp(e.UpdateIntervallStunden, Updates.UpdateQuelle.MinIntervallStunden, Updates.UpdateQuelle.MaxIntervallStunden),
        };
        return korrigiert.Equals(e) ? e : korrigiert;
    }

    private static string TextOderStandard(string? wert, string standard) =>
        string.IsNullOrWhiteSpace(wert) ? standard : wert.Trim();

    private static IReadOnlyList<string> HervorhebungenBereinigen(IReadOnlyList<string>? woerter)
    {
        if (woerter is null)
            return [];

        var bereinigt = new List<string>(woerter.Count);
        var gesehen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var wort in woerter)
        {
            if (string.IsNullOrWhiteSpace(wort))
                continue;
            var getrimmt = wort.Trim();
            if (gesehen.Add(getrimmt))
                bereinigt.Add(getrimmt);
        }

        // Unveränderte Liste behalten, damit Einstellungen.Equals gleiche Stände erkennt.
        return bereinigt.SequenceEqual(woerter, StringComparer.Ordinal) ? woerter : bereinigt;
    }

    private static bool IstGueltig(Fensterlage? lage) =>
        lage is not null
        && double.IsFinite(lage.Links)
        && double.IsFinite(lage.Oben)
        && double.IsFinite(lage.Breite)
        && double.IsFinite(lage.Hoehe)
        && lage.Breite > 0
        && lage.Hoehe > 0;
}
