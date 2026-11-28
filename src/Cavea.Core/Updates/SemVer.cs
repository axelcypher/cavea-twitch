using System.Globalization;

namespace Cavea.Core.Updates;

/// <summary>
/// Versionsnummer <c>major.minor.patch[-vorab][+build]</c> nach Semantic Versioning: Build-Angaben zählen nicht, ein
/// führendes <c>v</c> ist erlaubt. Eine Vorabversion ist älter als ihr Release.
/// </summary>
public sealed class SemVer : IComparable<SemVer>, IEquatable<SemVer>
{
    private SemVer(ulong major, ulong minor, ulong patch, IReadOnlyList<string> vorab)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Vorab = vorab;
    }

    /// <summary>0.0.0, wenn sich die eigene Version nicht lesen lässt.</summary>
    public static SemVer Null { get; } = new(0, 0, 0, []);

    public ulong Major { get; }

    public ulong Minor { get; }

    public ulong Patch { get; }

    /// <summary>Kennungen der Vorabversion (<c>rc.1</c> ergibt <c>["rc", "1"]</c>); leer bei einem Release.</summary>
    public IReadOnlyList<string> Vorab { get; }

    /// <summary>Ob es eine Vorabversion ist (<c>1.2.3-rc.1</c>).</summary>
    public bool IstVorabversion => Vorab.Count > 0;

    public static bool operator ==(SemVer? a, SemVer? b) => a is null ? b is null : a.Equals(b);

    public static bool operator !=(SemVer? a, SemVer? b) => !(a == b);

    public static bool operator <(SemVer a, SemVer b) => Vergleichen(a, b) < 0;

    public static bool operator >(SemVer a, SemVer b) => Vergleichen(a, b) > 0;

    public static bool operator <=(SemVer a, SemVer b) => Vergleichen(a, b) <= 0;

    public static bool operator >=(SemVer a, SemVer b) => Vergleichen(a, b) >= 0;

    /// <summary>Liest <c>1.2.3</c>, <c>v1.2.3-rc.1</c> oder <c>1.2.3+build</c>.</summary>
    /// <returns>null, wenn der Text keine Versionsnummer ist.</returns>
    public static SemVer? Lesen(string? text)
    {
        if (text is null)
            return null;
        var t = text.Trim();
        if (t.StartsWith('v'))
            t = t[1..];
        var plus = t.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
            t = t[..plus];
        string? vorab = null;
        var minus = t.IndexOf('-', StringComparison.Ordinal);
        if (minus >= 0)
        {
            vorab = t[(minus + 1)..];
            t = t[..minus];
        }

        var teile = t.Split('.');
        if (teile.Length != 3 || !Zahl(teile[0], out var major) || !Zahl(teile[1], out var minor) || !Zahl(teile[2], out var patch))
            return null;

        string[] kennungen = [];
        if (vorab is not null)
        {
            kennungen = vorab.Split('.');
            if (kennungen.Any(k => k.Length == 0 || !k.All(z => char.IsAsciiLetterOrDigit(z) || z == '-')))
                return null;
        }

        return new SemVer(major, minor, patch, kennungen);
    }

    public int CompareTo(SemVer? other) => other is null ? 1 : Vergleichen(this, other);

    public bool Equals(SemVer? other) => other is not null && Vergleichen(this, other) == 0;

    public override bool Equals(object? obj) => obj is SemVer andere && Equals(andere);

    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch, string.Join('.', Vorab));

    public override string ToString() =>
        Vorab.Count == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}")
            : string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}-{string.Join('.', Vorab)}");

    private static bool Zahl(string teil, out ulong wert)
    {
        wert = 0;
        return teil.Length > 0
            && teil.All(char.IsAsciiDigit)
            && (teil.Length == 1 || teil[0] != '0')
            && ulong.TryParse(teil, NumberStyles.None, CultureInfo.InvariantCulture, out wert);
    }

    /// <summary>Rangfolge nach Semantic Versioning: Zahlen numerisch und unter Text, Text nach ASCII.</summary>
    private static int Vergleichen(SemVer a, SemVer b)
    {
        var kern = (a.Major, a.Minor, a.Patch).CompareTo((b.Major, b.Minor, b.Patch));
        if (kern != 0)
            return kern;
        if (a.Vorab.Count == 0 || b.Vorab.Count == 0)
            return VorabOhne(a, b);
        for (var i = 0; i < Math.Min(a.Vorab.Count, b.Vorab.Count); i++)
        {
            var o = KennungVergleichen(a.Vorab[i], b.Vorab[i]);
            if (o != 0)
                return o;
        }

        return a.Vorab.Count.CompareTo(b.Vorab.Count);
    }

    /// <summary>Mindestens eine Seite ist ein Release: Das Release ist neuer.</summary>
    private static int VorabOhne(SemVer a, SemVer b) => (a.Vorab.Count == 0, b.Vorab.Count == 0) switch
    {
        (true, true) => 0,
        (true, false) => 1,
        _ => -1,
    };

    private static int KennungVergleichen(string a, string b)
    {
        var aZahl = a.All(char.IsAsciiDigit) && ulong.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out var x) ? x : (ulong?)null;
        var bZahl = b.All(char.IsAsciiDigit) && ulong.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : (ulong?)null;
        return (aZahl, bZahl) switch
        {
            ({ } p, { } q) => p.CompareTo(q),
            ({ }, null) => -1,
            (null, { }) => 1,
            _ => string.CompareOrdinal(a, b) switch { < 0 => -1, > 0 => 1, _ => 0 },
        };
    }
}
