using Cavea.Core.Gemeinsam;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Infrastruktur;

/// <summary>Hilfen für bewusst nicht abgewartete Aufgaben.</summary>
/// <remarks>
/// Regel: Erwartbare Fehler (Netz, Twitch, Datei) fängt die Aufgabe selbst und zeigt sie an Ort und Stelle. Was
/// trotzdem durchschlägt, ist unerwartet: Es wird protokolliert und über <see cref="UnerwarteterFehler"/> gemeldet,
/// woraufhin <see cref="GlobaleFehlerbehandlung"/> es dem Nutzer zeigt.
/// <para>
/// Bewusst ein statisches Ereignis statt eines injizierten Dienstes: <see cref="OhneWarten"/> ist eine Erweiterung
/// für über ein Dutzend Stellen, die heute nur ihren Logger brauchen; ein Dienst hieße einen weiteren Parameter in
/// jedem dieser Konstruktoren. Abonniert wird das Ereignis genau einmal, von der Fehlerbehandlung der
/// Kompositionswurzel, die es beim Freigeben wieder abmeldet. Tests abonnieren es nur kurz und filtern nach ihrem
/// Vorgang.
/// </para>
/// </remarks>
public static class AufgabenErweiterungen
{
    /// <summary>
    /// Unerwarteter Fehler einer nicht abgewarteten Aufgabe. Kommt auf dem Thread, auf dem die Aufgabe endete;
    /// Empfänger mit Oberfläche wechseln selbst auf den UI-Thread.
    /// </summary>
    public static event EventHandler<HintergrundFehler>? UnerwarteterFehler;

    /// <summary>
    /// Lässt die Aufgabe weiterlaufen, ohne auf sie zu warten. Ein Fehler geht nicht verloren: Er wird protokolliert
    /// und als <see cref="UnerwarteterFehler"/> gemeldet. Abbrüche gelten nicht als Fehler.
    /// </summary>
    /// <param name="aufgabe">Die laufende Aufgabe.</param>
    /// <param name="logger">Ziel des Protokolleintrags.</param>
    /// <param name="vorgang">Kurzer Name des Vorgangs für Meldung und Protokoll, z. B. „Kanalpunkte öffnen“.</param>
    public static void OhneWarten(this Task aufgabe, ILogger logger, string vorgang)
    {
        ArgumentNullException.ThrowIfNull(aufgabe);
        ArgumentNullException.ThrowIfNull(logger);
        aufgabe.ContinueWith(
            t =>
            {
                var fehler = t.Exception!.InnerExceptions.Count == 1 ? t.Exception.InnerExceptions[0] : t.Exception;
                logger.LogError(fehler, "{Vorgang} ist fehlgeschlagen.", vorgang);
                Ereignisse.Ausloesen(UnerwarteterFehler, t, new HintergrundFehler(fehler, vorgang), logger);
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
