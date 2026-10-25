namespace Cavea.App.Infrastruktur;

/// <summary>Unerwarteter Fehler einer nicht abgewarteten Aufgabe; nennt den Vorgang für Meldung und Protokoll.</summary>
public sealed class HintergrundFehler : Exception
{
    /// <summary>Erzeugt den Fehler ohne Angaben.</summary>
    public HintergrundFehler()
        : this("Ein Hintergrundvorgang ist fehlgeschlagen.")
    {
    }

    /// <summary>Erzeugt den Fehler mit eigener Meldung.</summary>
    public HintergrundFehler(string message)
        : base(message) => Vorgang = string.Empty;

    /// <summary>Erzeugt den Fehler mit eigener Meldung und Ursache.</summary>
    public HintergrundFehler(string message, Exception innerException)
        : base(message, innerException) => Vorgang = string.Empty;

    /// <summary>Erzeugt den Fehler für einen Vorgang und seine Ursache.</summary>
    public HintergrundFehler(Exception ursache, string vorgang)
        : base($"{vorgang} ist fehlgeschlagen: {ursache?.Message}", ursache) => Vorgang = vorgang;

    /// <summary>Kurzer Name des Vorgangs, z. B. „Kanalpunkte öffnen“; leer, wenn unbekannt.</summary>
    public string Vorgang { get; }
}
