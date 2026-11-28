namespace Cavea.Core.Updates;

/// <summary>Wann die nächste Prüfung fällig ist: ein Intervall nach der letzten erfolgreichen, nach Fehlern mit wachsender Wartezeit.</summary>
/// <param name="Intervall">Abstand der Prüfungen.</param>
/// <param name="LetztePruefung">Die letzte erfolgreiche Prüfung (null: noch keine).</param>
/// <param name="Fehlschlaege">Gescheiterte Prüfungen in Folge.</param>
/// <param name="LetzterFehlschlag">Wann die letzte davon scheiterte.</param>
/// <param name="NichtVor">Keine Prüfung vor dieser Zeit (die Wartezeit nach dem Start).</param>
public readonly record struct Pruefplan(
    TimeSpan Intervall,
    DateTimeOffset? LetztePruefung,
    int Fehlschlaege,
    DateTimeOffset? LetzterFehlschlag,
    DateTimeOffset NichtVor)
{
    /// <summary>Die erste Prüfung nach dem Start (nach der Anmeldung ist das Netz womöglich noch nicht da).</summary>
    public static readonly TimeSpan Startverzoegerung = TimeSpan.FromSeconds(60);

    /// <summary>Wartezeit nach dem ersten Fehlschlag; sie verdoppelt sich je weiterem.</summary>
    public static readonly TimeSpan ErsteWiederholung = TimeSpan.FromMinutes(2);

    /// <summary>Längste Wartezeit nach Fehlschlägen.</summary>
    public static readonly TimeSpan LaengsteWiederholung = TimeSpan.FromHours(6);

    /// <summary>Liegt die letzte Prüfung weiter als das in der Zukunft, wurde die Uhr zurückgestellt: sofort prüfen.</summary>
    private static readonly TimeSpan Uhrabweichung = TimeSpan.FromHours(24);

    /// <summary>Wartezeit nach <paramref name="fehlschlaege"/> Fehlschlägen in Folge, höchstens ein Intervall.</summary>
    public static TimeSpan Wiederholung(int fehlschlaege, TimeSpan intervall)
    {
        var faktor = Math.Pow(2, Math.Min(Math.Max(fehlschlaege - 1, 0), 20));
        var wartezeit = TimeSpan.FromTicks((long)Math.Min(ErsteWiederholung.Ticks * faktor, LaengsteWiederholung.Ticks));
        if (wartezeit > intervall)
            wartezeit = intervall;
        return wartezeit < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wartezeit;
    }

    /// <summary>Wann die nächste Prüfung fällig ist (eine Zeit &lt;= jetzt heißt „jetzt“).</summary>
    public DateTimeOffset Naechste(DateTimeOffset jetzt)
    {
        var faellig = LetztePruefung is { } letzte && letzte <= jetzt + Uhrabweichung ? letzte + Intervall : DateTimeOffset.MinValue;
        if (LetzterFehlschlag is { } fehlschlag && Fehlschlaege > 0 && fehlschlag >= faellig)
            faellig = fehlschlag + Wiederholung(Fehlschlaege, Intervall);
        return faellig > NichtVor ? faellig : NichtVor;
    }
}
