using System.Diagnostics.CodeAnalysis;

namespace Cavea.Core.Anmeldedaten;

/// <summary>
/// Ein Feld in Vault (Mount, Pfad, Feld) und der Eintrag im Windows-Tresor, den Castellan daraus füllt. Namensregel
/// aller Latinum-Apps: <c>Tresor-Name = &lt;mount&gt;/&lt;pfad&gt;/&lt;FELD&gt;</c>, etwa Vault
/// <c>apps/server/yamtrack/api-cavea#TOKEN</c> → Eintrag <c>apps/server/yamtrack/api-cavea/TOKEN</c>.
/// </summary>
/// <remarks>
/// Nur über <see cref="Erzeugen"/>, <see cref="AusVerweis"/> oder <see cref="AusRegelname"/> zu bekommen, also immer gültig.
/// </remarks>
public sealed record VaultQuelle
{
    /// <summary>So beginnt ein Verweis auf einen eigenen Vault-Pfad: <c>vault:&lt;mount&gt;/&lt;pfad&gt;#&lt;FELD&gt;</c>.</summary>
    public const string VerweisPraefix = "vault:";

    /// <summary>
    /// Erstes Segment eines Tresor-Namens, der nach der Namensregel aus Vault gefüllt wird (<see cref="AusRegelname"/>),
    /// zugleich der Mount aller Standardpfade.
    /// </summary>
    public const string RegelMount = "apps";

    /// <summary>Längster erlaubter Tresor-Name.</summary>
    public const int MaxTresorName = 256;

    /// <summary>Höchstens so viele Segmente hat ein Pfad.</summary>
    public const int MaxPfadSegmente = 8;

    /// <summary>Längster erlaubter Feldname.</summary>
    public const int MaxFeld = 64;

    private VaultQuelle(string mount, string pfad, string feld)
    {
        Mount = mount;
        Pfad = pfad;
        Feld = feld;
    }

    /// <summary>Der Mount, ein Segment, etwa <c>apps</c>.</summary>
    public string Mount { get; }

    /// <summary>Der Pfad unter dem Mount, etwa <c>server/yamtrack/api-cavea</c>.</summary>
    public string Pfad { get; }

    /// <summary>Das Feld im Secret, etwa <c>TOKEN</c>.</summary>
    public string Feld { get; }

    /// <summary>Der Name des Eintrags im Windows-Tresor: <c>&lt;mount&gt;/&lt;pfad&gt;/&lt;FELD&gt;</c>.</summary>
    public string TresorName => $"{Mount}/{Pfad}/{Feld}";

    /// <summary>Die Quelle in der Schreibweise von Vault: <c>&lt;mount&gt;/&lt;pfad&gt;#&lt;FELD&gt;</c>.</summary>
    public string Anzeige => $"{Mount}/{Pfad}#{Feld}";

    /// <summary>Der Verweis, wie er in den Einstellungen steht: <c>vault:&lt;mount&gt;/&lt;pfad&gt;#&lt;FELD&gt;</c>.</summary>
    public string Verweis => VerweisPraefix + Anzeige;

    /// <summary>Eine geprüfte Quelle.</summary>
    /// <exception cref="ArgumentException">Wenn ein Teil gegen die Regeln von <see cref="Pruefen"/> verstößt.</exception>
    public static VaultQuelle Erzeugen(string mount, string pfad, string feld) =>
        Pruefen(mount, pfad, feld) is { } fehler ? throw new ArgumentException(fehler) : new VaultQuelle(mount, pfad, feld);

    /// <summary>
    /// Prüft die Teile nach den Regeln der App-Listen: Mount ein Segment aus <c>[A-Za-z0-9_.-]</c>, nicht <c>.</c>
    /// oder <c>..</c>; Pfad 1–8 solche Segmente, durch <c>/</c> getrennt, ohne <c>/</c> am Anfang oder Ende und ohne
    /// <c>data/</c> am Anfang; Feld 1–64 Zeichen aus <c>[A-Za-z0-9_.-]</c>; Tresor-Name höchstens 256 Zeichen.
    /// </summary>
    /// <returns>null, wenn alles passt, sonst der erste Verstoß als Satz.</returns>
    public static string? Pruefen(string? mount, string? pfad, string? feld)
    {
        if (!IstSegment(mount))
            return "Der Mount muss ein einzelnes Segment aus Buchstaben, Ziffern, „_“, „.“ und „-“ sein, etwa „apps“.";
        if (string.IsNullOrEmpty(pfad))
            return "Der Pfad fehlt, etwa „server/yamtrack/api-cavea“.";
        var segmente = pfad.Split('/');
        if (segmente.Length > MaxPfadSegmente || !segmente.All(IstSegment))
            return $"Der Pfad muss aus 1 bis {MaxPfadSegmente} Segmenten aus Buchstaben, Ziffern, „_“, „.“ und „-“ bestehen, getrennt durch „/“.";
        if (pfad.StartsWith("data/", StringComparison.Ordinal))
            return "Der Pfad darf nicht mit „data/“ beginnen; gemeint ist der Pfad des Secrets ohne den API-Teil.";
        if (string.IsNullOrEmpty(feld) || feld.Length > MaxFeld || !feld.All(IstErlaubtesZeichen))
            return $"Das Feld muss 1 bis {MaxFeld} Zeichen aus Buchstaben, Ziffern, „_“, „.“ und „-“ haben, etwa „TOKEN“.";
        if (mount.Length + pfad.Length + feld.Length + 2 > MaxTresorName)
            return $"Der Name im Windows-Tresor wäre länger als {MaxTresorName} Zeichen.";
        return null;
    }

    /// <summary>Liest einen Verweis <c>vault:&lt;mount&gt;/&lt;pfad&gt;#&lt;FELD&gt;</c>.</summary>
    /// <returns>Die Quelle oder null, wenn der Text kein gültiger Verweis ist.</returns>
    public static VaultQuelle? AusVerweis(string? verweis) => Zerlegen(verweis, out var quelle) is null ? quelle : null;

    /// <summary>Prüft einen Verweis <c>vault:&lt;mount&gt;/&lt;pfad&gt;#&lt;FELD&gt;</c>.</summary>
    /// <returns>null, wenn er gültig ist, sonst der Grund als Satz.</returns>
    public static string? VerweisPruefen(string? verweis) => Zerlegen(verweis, out _);

    /// <summary>
    /// Liest einen Tresor-Namen nach der Namensregel zurück: <c>apps/&lt;pfad…&gt;/&lt;FELD&gt;</c> mit erstem Segment
    /// genau <see cref="RegelMount"/> und mindestens drei Segmenten; das letzte Segment ist das Feld, die mittleren sind
    /// der Pfad. Mount, Pfad und Feld müssen dieselbe Prüfung bestehen wie bei einem <c>vault:</c>-Verweis
    /// (<see cref="Pruefen"/>), und der <see cref="TresorName"/> der Quelle muss genau <paramref name="tresorName"/> sein.
    /// </summary>
    /// <returns>Die Quelle, aus der Castellan diesen Eintrag füllt, oder null für jeden anderen Namen.</returns>
    public static VaultQuelle? AusRegelname(string? tresorName)
    {
        if (tresorName is null)
            return null;
        var segmente = tresorName.Split('/');
        if (segmente.Length < 3 || !string.Equals(segmente[0], RegelMount, StringComparison.Ordinal))
            return null;

        var pfad = string.Join('/', segmente[1..^1]);
        var feld = segmente[^1];
        if (Pruefen(RegelMount, pfad, feld) is not null)
            return null;
        var quelle = new VaultQuelle(RegelMount, pfad, feld);

        // Nach dem Zerlegen oben immer wahr; bleibt als Schutz, falls sich das Zerlegen oder die Namensregel ändert.
        return string.Equals(quelle.TresorName, tresorName, StringComparison.Ordinal) ? quelle : null;
    }

    private static string? Zerlegen(string? verweis, out VaultQuelle? quelle)
    {
        quelle = null;
        if (verweis is null || !verweis.StartsWith(VerweisPraefix, StringComparison.Ordinal))
            return $"Ein eigener Pfad beginnt mit „{VerweisPraefix}“.";

        var rest = verweis.AsSpan(VerweisPraefix.Length);
        var raute = rest.IndexOf('#');
        if (raute < 0 || rest[(raute + 1)..].Contains('#'))
            return $"Ein eigener Pfad hat die Form „{VerweisPraefix}<mount>/<pfad>#<FELD>“ mit genau einem „#“.";
        var schraeg = rest[..raute].IndexOf('/');
        if (schraeg < 0)
            return $"Ein eigener Pfad hat die Form „{VerweisPraefix}<mount>/<pfad>#<FELD>“; es fehlt der Pfad unter dem Mount.";

        var mount = rest[..schraeg].ToString();
        var pfad = rest[(schraeg + 1)..raute].ToString();
        var feld = rest[(raute + 1)..].ToString();
        if (Pruefen(mount, pfad, feld) is { } fehler)
            return fehler;
        quelle = new VaultQuelle(mount, pfad, feld);
        return null;
    }

    private static bool IstSegment([NotNullWhen(true)] string? segment) =>
        !string.IsNullOrEmpty(segment) && segment is not "." and not ".." && segment.All(IstErlaubtesZeichen);

    private static bool IstErlaubtesZeichen(char z) => char.IsAsciiLetterOrDigit(z) || z is '_' or '.' or '-';
}
