namespace Cavea.Core.Anmeldedaten;

/// <summary>Woher ein Zugangswert kommt.</summary>
public enum VerweisArt
{
    /// <summary>Feld leer: der Tresor-Eintrag aus dem Standardpfad (<see cref="Zugangstabelle"/>); steht in der App-Liste.</summary>
    Standard,

    /// <summary><c>vault:&lt;mount&gt;/&lt;pfad&gt;#&lt;FELD&gt;</c>: der Tresor-Eintrag zu diesem Vault-Pfad; steht in der App-Liste.</summary>
    Vault,

    /// <summary><c>credman:&lt;name&gt;</c>: ein beliebiger, von Hand gepflegter Tresor-Eintrag; nicht in der App-Liste.</summary>
    Credman,
}

/// <summary>
/// Ein aufgelöster Verweis eines Zugangsfelds: welcher Eintrag im Windows-Tresor gelesen wird und, außer bei
/// <see cref="VerweisArt.Credman"/>, aus welchem Vault-Feld Castellan ihn füllt.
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
    /// Löst den Text eines Zugangsfelds auf: leer heißt Standard, sonst <c>vault:…</c> oder <c>credman:…</c>.
    /// </summary>
    /// <returns>Den Verweis oder null, wenn der Text ungültig ist (siehe <see cref="Pruefen"/>).</returns>
    /// <remarks>Ein <c>vault:</c>-Verweis genau auf <paramref name="standard"/> ist der Standard.</remarks>
    public static Zugangsverweis? Lesen(string? text, VaultQuelle standard)
    {
        ArgumentNullException.ThrowIfNull(standard);
        if (string.IsNullOrWhiteSpace(text))
            return Standard(standard);
        if (Pruefen(text) is not null)
            return null;

        var getrimmt = text.Trim();
        if (getrimmt.StartsWith(CredmanPraefix, StringComparison.Ordinal))
            return new(VerweisArt.Credman, getrimmt[CredmanPraefix.Length..], null);
        var quelle = VaultQuelle.AusVerweis(getrimmt)!;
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
            return name.Length is > 0 and <= VaultQuelle.MaxTresorName && !name.Any(char.IsControl) && name.Trim().Length == name.Length
                ? null
                : $"Nach „{CredmanPraefix}“ folgt der Name eines Eintrags im Windows-Tresor (1 bis {VaultQuelle.MaxTresorName} Zeichen).";
        }

        if (getrimmt.StartsWith(VaultQuelle.VerweisPraefix, StringComparison.Ordinal))
            return VaultQuelle.VerweisPruefen(getrimmt);

        return $"Leer lassen für den Standard, sonst „{VaultQuelle.VerweisPraefix}<mount>/<pfad>#<FELD>“ oder „{CredmanPraefix}<Name>“.";
    }

    /// <summary>
    /// Der Text, wie er gespeichert wird: getrimmt, ungültig oder leer als null (Standard).
    /// </summary>
    public static string? Bereinigen(string? text) =>
        string.IsNullOrWhiteSpace(text) || Pruefen(text) is not null ? null : text.Trim();

    /// <summary>
    /// Wie <see cref="Bereinigen(string?)"/>; ein <c>vault:</c>-Verweis genau auf <paramref name="standard"/> wird
    /// ebenfalls null, damit er wie der Standard gilt (samt Ersatz über den alten Namen).
    /// </summary>
    public static string? Bereinigen(string? text, VaultQuelle standard)
    {
        ArgumentNullException.ThrowIfNull(standard);
        var bereinigt = Bereinigen(text);
        return bereinigt is not null && VaultQuelle.AusVerweis(bereinigt) == standard ? null : bereinigt;
    }
}
