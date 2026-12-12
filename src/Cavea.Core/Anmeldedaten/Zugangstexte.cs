namespace Cavea.Core.Anmeldedaten;

/// <summary>
/// Die Texte zu fehlenden Einträgen im Windows-Tresor, gleich formuliert in allen Latinum-Apps (Einstellungen,
/// Einrichtung, Updates, Yamtrack).
/// </summary>
public static class Zugangstexte
{
    /// <summary>Ein fehlender Eintrag, den Castellan aus <paramref name="quelle"/> (<c>&lt;mount&gt;/&lt;pfad&gt;#&lt;FELD&gt;</c>) anlegt.</summary>
    public static string Fehlt(string tresorName, string quelle) =>
        $"Eintrag „{tresorName}“ fehlt im Windows-Tresor. Castellan legt ihn aus Vault an ({quelle}); ohne Castellan unter Einstellungen › Zugangsdaten von Hand speichern.";

    /// <summary>
    /// Ein fehlender Eintrag zu einem Verweis: mit Vault-Quelle für Standard, <c>vault:</c> und <c>credman:</c>-Namen nach
    /// der Namensregel; einen anderen <c>credman:</c>-Eintrag pflegt man selbst.
    /// </summary>
    public static string Fehlt(Zugangsverweis verweis)
    {
        ArgumentNullException.ThrowIfNull(verweis);
        return verweis.Quelle is { } quelle
            ? Fehlt(verweis.TresorName, quelle.Anzeige)
            : $"Eintrag „{verweis.TresorName}“ fehlt im Windows-Tresor; er wird von Hand gepflegt (credman:).";
    }
}
