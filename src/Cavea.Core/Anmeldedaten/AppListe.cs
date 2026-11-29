using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using Cavea.Core.Updates;

namespace Cavea.Core.Anmeldedaten;

/// <summary>Ein Eintrag der App-Liste: Tresor-Name, Vault-Quelle und Zweck, nie ein Wert.</summary>
/// <param name="Target">Name des generischen Eintrags im Windows-Tresor.</param>
/// <param name="Mount">Mount in Vault.</param>
/// <param name="Path">Pfad unter dem Mount.</param>
/// <param name="Field">Feld im Secret.</param>
/// <param name="Purpose">Klartext für die Anzeige.</param>
public sealed record AppListenEintrag(string Target, string Mount, string Path, string Field, string Purpose)
{
    /// <summary>Die Quelle in der Schreibweise von Vault: <c>&lt;mount&gt;/&lt;pfad&gt;#&lt;FELD&gt;</c>.</summary>
    public string QuelleAnzeige => $"{Mount}/{Path}#{Field}";
}

/// <summary>
/// Die App-Liste (Manifest) einer Latinum-App unter <c>%LOCALAPPDATA%\Latinum\credentials\&lt;app&gt;.json</c>: genau die
/// Einträge im Windows-Tresor, die die App gerade liest. Castellan liest alle Listen und füllt den Tresor aus Vault;
/// so muss Castellan nicht wissen, was Cavea braucht.
/// </summary>
/// <param name="Format">Formatversion, derzeit <see cref="AktuellesFormat"/>.</param>
/// <param name="App">Kennung der App, gleich dem Dateinamen ohne <c>.json</c>.</param>
/// <param name="DisplayName">Anzeigename der App.</param>
/// <param name="Credentials">Die Einträge, nach <see cref="AppListenEintrag.Target"/> sortiert.</param>
public sealed partial record AppListe(int Format, string App, string DisplayName, IReadOnlyList<AppListenEintrag> Credentials)
{
    /// <summary>Die Formatversion, die Cavea schreibt; höhere werden abgelehnt.</summary>
    public const int AktuellesFormat = 1;

    /// <summary>Größte erlaubte Datei in Bytes.</summary>
    public const int MaxBytes = 64 * 1024;

    /// <summary>Höchstzahl der Einträge.</summary>
    public const int MaxEintraege = 128;

    /// <summary>Längster erlaubter Zweck.</summary>
    public const int MaxZweck = 200;

    /// <summary>Längster erlaubter Anzeigename.</summary>
    public const int MaxAnzeigename = 40;

    /// <summary>Caveas Kennung (Dateiname <c>cavea.json</c>).</summary>
    public const string CaveaKennung = "cavea";

    private static readonly JsonWriterOptions SchreibOptionen = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    /// <summary>
    /// Caveas Liste nach den gespeicherten Einstellungen: die Twitch-Client-ID immer, Yamtrack-Adresse und -Token nur
    /// bei eingeschaltetem Yamtrack, jeweils mit Standard, eigenem <c>vault:</c>-Pfad oder <c>credman:</c>-Namen nach
    /// der Namensregel (andere <c>credman:</c>-Namen gehören nicht hinein), dazu immer das Update-Token.
    /// </summary>
    public static AppListe FuerCavea(Einstellungen.Einstellungen einstellungen)
    {
        ArgumentNullException.ThrowIfNull(einstellungen);
        var eintraege = new List<AppListenEintrag>();

        void Hinzufuegen(ZugangsEintrag zugang)
        {
            if (Zugangstabelle.Verweis(einstellungen, zugang.Zugang).Quelle is { } quelle)
                eintraege.Add(new AppListenEintrag(quelle.TresorName, quelle.Mount, quelle.Pfad, quelle.Feld, zugang.Zweck));
        }

        Hinzufuegen(Zugangstabelle.TwitchClientId);
        if (einstellungen.YamtrackAktiv)
        {
            Hinzufuegen(Zugangstabelle.YamtrackAdresse);
            Hinzufuegen(Zugangstabelle.YamtrackToken);
        }

        var update = Zugangstabelle.UpdateTokenQuelle;
        eintraege.Add(new AppListenEintrag(UpdateQuelle.TokenZiel, update.Mount, update.Pfad, update.Feld, Zugangstabelle.UpdateTokenZweck));

        var sortiert = eintraege
            .DistinctBy(e => e.Target, StringComparer.OrdinalIgnoreCase)
            .OrderBy(e => e.Target, StringComparer.Ordinal)
            .ToArray();
        return new AppListe(AktuellesFormat, CaveaKennung, "Cavea", sortiert);
    }

    /// <summary>
    /// Prüft die Liste nach den gemeinsamen Regeln: Format, Kennung, Anzeigename, höchstens 128 Einträge, jeder mit
    /// gültiger Quelle, <c>target</c> genau <c>&lt;mount&gt;/&lt;path&gt;/&lt;field&gt;</c> (einzige Ausnahme das
    /// Update-Token) und je Liste eindeutig ohne Rücksicht auf Groß- und Kleinschreibung, Zweck höchstens 200 Zeichen.
    /// </summary>
    /// <returns>null, wenn alles passt, sonst der erste Verstoß.</returns>
    public static string? Pruefen(AppListe liste)
    {
        ArgumentNullException.ThrowIfNull(liste);
        if (liste.Format != AktuellesFormat)
            return $"Format {liste.Format} wird nicht unterstützt.";
        if (liste.App is null || !KennungMuster().IsMatch(liste.App))
            return "Die Kennung der App muss aus a–z, 0–9 und „-“ bestehen, mit einem Buchstaben beginnen und höchstens 32 Zeichen haben.";
        if (string.IsNullOrWhiteSpace(liste.DisplayName) || liste.DisplayName.Length > MaxAnzeigename)
            return $"Der Anzeigename muss 1 bis {MaxAnzeigename} Zeichen haben.";
        if (liste.Credentials is null || liste.Credentials.Count > MaxEintraege)
            return $"Die Liste darf höchstens {MaxEintraege} Einträge haben.";

        var gesehen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var eintrag in liste.Credentials)
        {
            if (VaultQuelle.Pruefen(eintrag.Mount, eintrag.Path, eintrag.Field) is { } fehler)
                return $"Eintrag „{eintrag.Target}“: {fehler}";
            var regelname = $"{eintrag.Mount}/{eintrag.Path}/{eintrag.Field}";
            var istUpdateToken = eintrag.Target == UpdateQuelle.TokenZiel && regelname == Zugangstabelle.UpdateTokenQuelle.TresorName;
            if (eintrag.Target != regelname && !istUpdateToken)
                return $"Eintrag „{eintrag.Target}“: Der Name muss „{regelname}“ lauten.";
            if (eintrag.Target.Length > VaultQuelle.MaxTresorName)
                return $"Eintrag „{eintrag.Target}“: Der Name ist länger als {VaultQuelle.MaxTresorName} Zeichen.";
            if (eintrag.Purpose is null || eintrag.Purpose.Length > MaxZweck)
                return $"Eintrag „{eintrag.Target}“: Der Zweck darf höchstens {MaxZweck} Zeichen haben.";
            if (!gesehen.Add(eintrag.Target))
                return $"Eintrag „{eintrag.Target}“ steht doppelt in der Liste.";
        }

        return null;
    }

    /// <summary>Die Datei als UTF-8 ohne BOM, eingerückt, mit den Feldnamen der gemeinsamen Spezifikation.</summary>
    public static byte[] Serialisieren(AppListe liste)
    {
        ArgumentNullException.ThrowIfNull(liste);
        using var puffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(puffer, SchreibOptionen))
        {
            json.WriteStartObject();
            json.WriteNumber("format", liste.Format);
            json.WriteString("app", liste.App);
            json.WriteString("displayName", liste.DisplayName);
            json.WriteStartArray("credentials");
            foreach (var eintrag in liste.Credentials)
            {
                json.WriteStartObject();
                json.WriteString("target", eintrag.Target);
                json.WriteString("mount", eintrag.Mount);
                json.WriteString("path", eintrag.Path);
                json.WriteString("field", eintrag.Field);
                json.WriteString("purpose", eintrag.Purpose);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        puffer.WriteByte((byte)'\n');
        return puffer.ToArray();
    }

    /// <summary>Ob <paramref name="tresorName"/> in der Liste steht (ohne Rücksicht auf Groß- und Kleinschreibung).</summary>
    public bool Enthaelt(string tresorName) =>
        Credentials.Any(e => string.Equals(e.Target, tresorName, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex("^[a-z][a-z0-9-]{0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex KennungMuster();
}
