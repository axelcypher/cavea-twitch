using Cavea.Core.Kanaele;

namespace Cavea.App.Start;

/// <summary>
/// Die Befehlszeile von Cavea: <c>Cavea.exe --kanal &lt;Name oder Twitch-Adresse&gt;</c> öffnet den Kanal als Stream-Tab
/// im Vordergrund (mehrfach erlaubt, auch als <c>--kanal=&lt;…&gt;</c>). Läuft Cavea schon, übernimmt die laufende
/// Instanz (siehe <see cref="KanalWeitergabe"/>). So öffnen andere Programme wie Scry den richtigen Stream.
/// </summary>
/// <param name="Kanaele">Kleingeschriebene Logins in der Reihenfolge der Befehlszeile, ohne Doppelte, höchstens <see cref="MaxKanaele"/>.</param>
/// <param name="Unbekannt">Argumente, die Cavea nicht kennt oder nicht verwerten kann; sie werden geloggt und übergangen.</param>
public sealed record Startbefehl(IReadOnlyList<string> Kanaele, IReadOnlyList<string> Unbekannt)
{
    /// <summary>Der Schalter für einen Kanal.</summary>
    public const string KanalSchalter = "--kanal";

    /// <summary>Höchstzahl der Kanäle eines Startbefehls; weitere landen unter <see cref="Unbekannt"/>.</summary>
    public const int MaxKanaele = 10;

    /// <summary>Längste Darstellung eines unbekannten Arguments (für das Log).</summary>
    private const int MaxArgumentLaenge = 100;

    /// <summary>Ein Startbefehl ohne Angaben.</summary>
    public static Startbefehl Leer { get; } = new([], []);

    /// <summary>Liest die Argumente der Befehlszeile (ohne den Programmnamen).</summary>
    public static Startbefehl Lesen(IReadOnlyList<string>? argumente)
    {
        if (argumente is null || argumente.Count == 0)
            return Leer;

        var kanaele = new List<string>();
        var unbekannt = new List<string>();
        for (var i = 0; i < argumente.Count; i++)
        {
            var argument = argumente[i] ?? string.Empty;
            string? wert;
            string anzeige;
            if (string.Equals(argument, KanalSchalter, StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= argumente.Count)
                {
                    unbekannt.Add(Kuerzen(argument));
                    continue;
                }

                wert = argumente[++i];
                anzeige = $"{argument} {wert}";
            }
            else if (argument.StartsWith(KanalSchalter + "=", StringComparison.OrdinalIgnoreCase))
            {
                wert = argument[(KanalSchalter.Length + 1)..];
                anzeige = argument;
            }
            else
            {
                unbekannt.Add(Kuerzen(argument));
                continue;
            }

            if (KanalEingabe.LoginAus(wert) is not { } login || (kanaele.Count >= MaxKanaele && !kanaele.Contains(login)))
                unbekannt.Add(Kuerzen(anzeige));
            else if (!kanaele.Contains(login))
                kanaele.Add(login);
        }

        return new Startbefehl(kanaele, unbekannt);
    }

    private static string Kuerzen(string text)
    {
        var einzeilig = text.ReplaceLineEndings(" ");
        return einzeilig.Length <= MaxArgumentLaenge ? einzeilig : einzeilig[..MaxArgumentLaenge] + "…";
    }
}
