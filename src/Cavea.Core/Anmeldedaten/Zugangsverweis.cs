namespace Cavea.Core.Anmeldedaten;

/// <summary>Woher ein Zugangswert kommt.</summary>
public enum VerweisArt
{
    /// <summary>Feld leer: der Tresor-Eintrag aus dem Standardpfad (<see cref="Zugangstabelle"/>); steht in der App-Liste.</summary>
    Standard,

    /// <summary>
    /// <c>vault:&lt;mount&gt;/&lt;pfad&gt;#&lt;FELD&gt;</c>: der Tresor-Eintrag zu diesem Vault-Pfad; steht in der App-Liste.
    /// Ebenso ein <c>credman:</c>-Name nach der Namensregel (<c>credman:apps/&lt;pfad&gt;/&lt;FELD&gt;</c>, siehe
    /// <see cref="VaultQuelle.AusRegelname"/>): Er gilt wie <c>vault:apps/&lt;pfad&gt;#&lt;FELD&gt;</c>.
    /// </summary>
    Vault,

    /// <summary>
    /// <c>credman:&lt;name&gt;</c> mit einem Namen außerhalb der Namensregel: ein beliebiger, von Hand gepflegter
    /// Tresor-Eintrag; nicht in der App-Liste. Ein Name unter <c>apps/</c>, der der Regel nicht folgt, ist ungültig
    /// (<see cref="Zugangsverweis.Pruefen"/>).
    /// </summary>
    Credman,
}

/// <summary>
/// Ein aufgelöster Verweis eines Zugangsfelds: welcher Eintrag im Windows-Tresor gelesen wird und, außer bei
/// <see cref="VerweisArt.Credman"/> (von Hand gepflegte Namen außerhalb der Namensregel), aus welchem Vault-Feld
/// Castellan ihn füllt.
/// </summary>
/// <param name="Art">Die Form des Verweises.</param>
/// <param name="TresorName">Der Name des generischen Eintrags im Windows-Tresor.</param>
/// <param name="Quelle">Das Vault-Feld, aus dem Castellan den Eintrag füllt; null bei <see cref="VerweisArt.Credman"/>.</param>
public sealed record Zugangsverweis(VerweisArt Art, string TresorName, VaultQuelle? Quelle)
{
    /// <summary>So beginnt ein Verweis auf einen beliebigen Tresor-Eintrag.</summary>
    public const string CredmanPraefix = "credman:";

    /// <summary>Ob Castellan den Eintrag füllt, er also in die App-Liste gehört.</summary>
    public bool InAppListe => Quelle is not null;

    /// <summary>Der Standard: Eintrag nach der Namensregel aus <paramref name="standard"/>.</summary>
    public static Zugangsverweis Standard(VaultQuelle standard)
    {
        ArgumentNullException.ThrowIfNull(standard);
        return new(VerweisArt.Standard, standard.TresorName, standard);
    }

    /// <summary>
    /// Löst den Text eines Zugangsfelds auf: leer heißt Standard, sonst <c>vault:…</c> oder <c>credman:…</c>. Ein
    /// <c>credman:</c>-Name nach der Namensregel (<c>apps/&lt;pfad…&gt;/&lt;FELD&gt;</c>, siehe
    /// <see cref="VaultQuelle.AusRegelname"/>) gilt wie <c>vault:apps/&lt;pfad&gt;#&lt;FELD&gt;</c>: mit
    /// <see cref="Quelle"/>, also in der App-Liste. Nur andere <c>credman:</c>-Namen bleiben <see cref="VerweisArt.Credman"/>.
    /// </summary>
    /// <returns>Den Verweis oder null, wenn der Text ungültig ist (siehe <see cref="Pruefen"/>).</returns>
    /// <remarks>
    /// Ein <c>vault:</c>-Verweis genau auf <paramref name="standard"/> ist der Standard, ebenso ein <c>credman:</c>-Name
    /// genau gleich dem Standard-Eintrag.
    /// </remarks>
    public static Zugangsverweis? Lesen(string? text, VaultQuelle standard)
    {
        ArgumentNullException.ThrowIfNull(standard);
        if (string.IsNullOrWhiteSpace(text))
            return Standard(standard);
        if (Pruefen(text) is not null)
            return null;

        var getrimmt = text.Trim();
        VaultQuelle quelle;
        if (getrimmt.StartsWith(CredmanPraefix, StringComparison.Ordinal))
        {
            var name = getrimmt[CredmanPraefix.Length..];
            if (VaultQuelle.AusRegelname(name) is not { } regel)
                return new(VerweisArt.Credman, name, null);
            quelle = regel;
        }
        else
        {
            quelle = VaultQuelle.AusVerweis(getrimmt)!;
        }

        return quelle == standard ? Standard(standard) : new(VerweisArt.Vault, quelle.TresorName, quelle);
    }

    /// <summary>Prüft den Text eines Zugangsfelds; leer ist gültig (Standard).</summary>
    /// <returns>null, wenn er gültig ist, sonst der Grund als Satz für die Oberfläche.</returns>
    public static string? Pruefen(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var getrimmt = text.Trim();
        if (getrimmt.StartsWith(CredmanPraefix, StringComparison.Ordinal))
        {
            var name = getrimmt[CredmanPraefix.Length..];
            if (name.Length is 0 or > VaultQuelle.MaxTresorName || name.Any(char.IsControl) || name.Trim().Length != name.Length)
                return $"Nach „{CredmanPraefix}“ folgt der Name eines Eintrags im Windows-Tresor (1 bis {VaultQuelle.MaxTresorName} Zeichen).";

            // Ein Name unter „apps/“ ist ein Eintrag, den Castellan aus Vault füllt: nur nach der Namensregel. Der
            // abgetippte Platzhalter (die Vault-Quelle „apps/<pfad>#<FELD>“) oder „Apps/…“ nennte einen Eintrag, den
            // niemand anlegt.
            return UnterRegelMount(name) && VaultQuelle.AusRegelname(name) is null
                ? $"Ein Name unter „{VaultQuelle.RegelMount}/“ ist ein Eintrag, den Castellan aus Vault anlegt, und lautet " +
                  $"„{VaultQuelle.RegelMount}/<pfad>/<FELD>“. Für das Feld in Vault „{VaultQuelle.VerweisPraefix}" +
                  $"{VaultQuelle.RegelMount}/<pfad>#<FELD>“ schreiben oder das Feld leer lassen (Standard)."
                : null;
        }

        if (getrimmt.StartsWith(VaultQuelle.VerweisPraefix, StringComparison.Ordinal))
            return VaultQuelle.VerweisPruefen(getrimmt);

        return $"Leer lassen für den Standard, sonst „{VaultQuelle.VerweisPraefix}<mount>/<pfad>#<FELD>“ oder „{CredmanPraefix}<Name>“.";
    }

    /// <summary>
    /// Ob ein Tresor-Name mit dem Mount der Namensregel beginnt (<c>apps/</c> oder <c>apps#</c>, ohne Rücksicht auf
    /// Groß- und Kleinschreibung, wie der Windows-Tresor Namen vergleicht).
    /// </summary>
    private static bool UnterRegelMount(string name) =>
        name.Length > VaultQuelle.RegelMount.Length
        && name.StartsWith(VaultQuelle.RegelMount, StringComparison.OrdinalIgnoreCase)
        && name[VaultQuelle.RegelMount.Length] is '/' or '#';

    /// <summary>
    /// Der Text, wie er gespeichert wird: getrimmt, ungültig oder leer als null (Standard).
    /// </summary>
    public static string? Bereinigen(string? text) =>
        string.IsNullOrWhiteSpace(text) || Pruefen(text) is not null ? null : text.Trim();

    /// <summary>
    /// Wie <see cref="Bereinigen(string?)"/>; ein Verweis, der genau den Standard nennt (<c>vault:</c> auf
    /// <paramref name="standard"/> oder <c>credman:</c> mit dessen Tresor-Namen), wird ebenfalls null, damit er wie der
    /// Standard gilt (samt Ersatz über den alten Namen).
    /// </summary>
    public static string? Bereinigen(string? text, VaultQuelle standard)
    {
        ArgumentNullException.ThrowIfNull(standard);
        var bereinigt = Bereinigen(text);
        return bereinigt is not null && Lesen(bereinigt, standard) is { Art: VerweisArt.Standard } ? null : bereinigt;
    }
}
