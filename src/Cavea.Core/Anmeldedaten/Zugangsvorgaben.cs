using Microsoft.Extensions.Logging;

namespace Cavea.Core.Anmeldedaten;

/// <summary>Liest generische Einträge der Windows-Anmeldeinformationsverwaltung (Windows-Tresor).</summary>
public interface IAnmeldedaten
{
    /// <summary>
    /// Das Kennwort des generischen Eintrags <paramref name="ziel"/> ohne umgebende Leerzeichen; null, wenn es den
    /// Eintrag nicht gibt, er leer ist oder sich nicht lesen lässt.
    /// </summary>
    string? Lesen(string ziel);

    /// <summary>Ob es den Eintrag <paramref name="ziel"/> mit einem Wert gibt; der Wert selbst bleibt ungelesen, wo es geht.</summary>
    bool Vorhanden(string ziel);
}

/// <summary>Schreibt generische Einträge in den Windows-Tresor des angemeldeten Nutzers.</summary>
public interface IAnmeldedatenSchreiber
{
    /// <summary>Benutzername in jedem Eintrag, den eine Latinum-App schreibt.</summary>
    public const string Benutzer = "latinum";

    /// <summary>
    /// Legt den generischen Eintrag <paramref name="ziel"/> an oder ersetzt ihn: Benutzer <see cref="Benutzer"/>, Wert
    /// als UTF-16LE im Kennwort. Der Wert erscheint nie im Log.
    /// </summary>
    /// <exception cref="ArgumentException">Wenn der Wert leer oder zu lang ist.</exception>
    /// <exception cref="System.ComponentModel.Win32Exception">Wenn Windows den Eintrag nicht speichert.</exception>
    void Schreiben(string ziel, string wert);
}

/// <summary>
/// Zugangsdaten aus dem Windows-Tresor statt aus den Einstellungen: Twitch-Client-ID, Yamtrack-Adresse und
/// Yamtrack-Token. Was dort steht, hat Vorrang und lässt sich nur dort ändern. Welche Einträge gelesen werden, sagen
/// <see cref="Zugangstabelle"/> und die Verweise in den Einstellungen.
/// </summary>
/// <remarks>
/// Ein Stand beim Start (<see cref="ZugangsvorgabenQuelle"/>); Änderungen wirken nach einem Neustart. Bewusst kein
/// record: Dessen ToString würde das Token ausgeben.
/// </remarks>
public sealed class Zugangsvorgaben
{
    private readonly string?[] _werte;
    private readonly string?[] _herkunft;

    /// <summary>Feste Werte, als kämen sie aus den Standard-Einträgen (für Tests und Vorgaben ohne Tresor).</summary>
    public Zugangsvorgaben(string? twitchClientId, string? yamtrackAdresse, string? yamtrackToken)
        : this([Bereinigen(twitchClientId), Bereinigen(yamtrackAdresse), Bereinigen(yamtrackToken)], Zugangstabelle.Alle.Select(e => e.Standard.TresorName).ToArray())
    {
    }

    private Zugangsvorgaben(string?[] werte, string?[] herkunft)
    {
        _werte = werte;
        _herkunft = herkunft;
        for (var i = 0; i < _werte.Length; i++)
        {
            if (_werte[i] is null)
                _herkunft[i] = null;
        }
    }

    /// <summary>Nichts vorgegeben: Alles kommt aus den Einstellungen.</summary>
    public static Zugangsvorgaben Keine { get; } = new(null, null, null);

    public string? TwitchClientId => _werte[(int)Zugang.TwitchClientId];

    public string? YamtrackAdresse => _werte[(int)Zugang.YamtrackAdresse];

    public string? YamtrackToken => _werte[(int)Zugang.YamtrackToken];

    /// <summary>Der Tresor-Name, aus dem der Wert von <paramref name="zugang"/> stammt; null ohne Vorgabe.</summary>
    public string? Herkunft(Zugang zugang) => _herkunft[(int)zugang];

    /// <summary>
    /// Liest die Einträge nach den Verweisen in <paramref name="einstellungen"/> (leer heißt Standard) und protokolliert,
    /// welche es gibt (nie ihre Werte). Fehlt ein Standard-Eintrag, gilt der alte Name als Ersatz.
    /// </summary>
    public static Zugangsvorgaben Laden(IAnmeldedaten anmeldedaten, Einstellungen.Einstellungen einstellungen, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(anmeldedaten);
        ArgumentNullException.ThrowIfNull(einstellungen);
        ArgumentNullException.ThrowIfNull(logger);

        var werte = new string?[Zugangstabelle.Alle.Count];
        var herkunft = new string?[Zugangstabelle.Alle.Count];
        foreach (var eintrag in Zugangstabelle.Alle)
        {
            var i = (int)eintrag.Zugang;
            var verweis = Zugangstabelle.Verweis(einstellungen, eintrag.Zugang);
            werte[i] = Bereinigen(anmeldedaten.Lesen(verweis.TresorName));
            herkunft[i] = verweis.TresorName;
            if (werte[i] is null && verweis.Art == VerweisArt.Standard && Bereinigen(anmeldedaten.Lesen(eintrag.AlterName)) is { } alt)
            {
                werte[i] = alt;
                herkunft[i] = eintrag.AlterName;
                logger.LogInformation(
                    "Der Eintrag {Ziel} fehlt im Windows-Tresor; Cavea liest ersatzweise den alten Eintrag {Alt}.", verweis.TresorName, eintrag.AlterName);
            }
        }

        var vorgaben = new Zugangsvorgaben(werte, herkunft);
        if (vorgaben.Vorhandene().Any())
            logger.LogInformation("Aus der Windows-Anmeldeinformationsverwaltung: {Eintraege}.", vorgaben);
        return vorgaben;
    }

    /// <summary>Die Namen der vorhandenen Einträge, ohne Werte.</summary>
    public override string ToString() => Vorhandene().Any() ? string.Join(", ", Vorhandene()) : "keine";

    private IEnumerable<string> Vorhandene() => _herkunft.OfType<string>();

    private static string? Bereinigen(string? wert) => string.IsNullOrWhiteSpace(wert) ? null : wert.Trim();
}

/// <summary>
/// Hält die <see cref="Zugangsvorgaben"/> der laufenden Sitzung. <see cref="Laden"/> liest sie einmal, sobald die
/// gespeicherten Einstellungen (mit den eigenen Verweisen) bekannt sind; bis dahin gilt <see cref="Zugangsvorgaben.Keine"/>.
/// </summary>
public sealed class ZugangsvorgabenQuelle
{
    private readonly IAnmeldedaten? _anmeldedaten;
    private readonly ILogger? _logger;
    private Zugangsvorgaben _aktuell;

    /// <summary>Liest aus dem Windows-Tresor.</summary>
    public ZugangsvorgabenQuelle(IAnmeldedaten anmeldedaten, ILogger<ZugangsvorgabenQuelle> logger)
    {
        ArgumentNullException.ThrowIfNull(anmeldedaten);
        ArgumentNullException.ThrowIfNull(logger);
        _anmeldedaten = anmeldedaten;
        _logger = logger;
        _aktuell = Zugangsvorgaben.Keine;
    }

    /// <summary>Feste Vorgaben, die <see cref="Laden"/> nicht ändert (Kern ohne App, Tests).</summary>
    public ZugangsvorgabenQuelle(Zugangsvorgaben fest)
    {
        ArgumentNullException.ThrowIfNull(fest);
        _aktuell = fest;
    }

    /// <summary>Der zuletzt gelesene Stand.</summary>
    public Zugangsvorgaben Aktuell => Volatile.Read(ref _aktuell);

    /// <summary>Liest die Einträge nach den Verweisen in den gespeicherten <paramref name="einstellungen"/>.</summary>
    public Zugangsvorgaben Laden(Einstellungen.Einstellungen einstellungen)
    {
        ArgumentNullException.ThrowIfNull(einstellungen);
        if (_anmeldedaten is null || _logger is null)
            return Aktuell;

        var vorgaben = Zugangsvorgaben.Laden(_anmeldedaten, einstellungen, _logger);
        Volatile.Write(ref _aktuell, vorgaben);
        return vorgaben;
    }
}
