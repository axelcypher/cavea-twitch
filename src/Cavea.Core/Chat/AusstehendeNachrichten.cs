namespace Cavea.Core.Chat;

/// <summary>
/// Eigene Nachrichten eines Kanals, die noch auf ihr USERSTATE warten. Twitch bestätigt in Sendereihenfolge;
/// abgewiesene Nachrichten bekommen stattdessen ein NOTICE, still verworfene gar nichts.
/// </summary>
/// <remarks>Threadsicher. Die Frist misst die monotone Uhr, damit Sprünge der Systemzeit keine Bestätigung verlieren.</remarks>
internal sealed class AusstehendeNachrichten(TimeSpan frist, TimeProvider zeit)
{
    private readonly Lock _sperre = new();
    private readonly Queue<Eintrag> _schlange = new();

    /// <summary>Reiht vor dem Senden ein, denn das USERSTATE kann eintreffen, bevor das Senden zurückkehrt.</summary>
    public Eintrag Einreihen(string text, string? antwortAuf)
    {
        var eintrag = new Eintrag(text, antwortAuf);
        lock (_sperre)
            _schlange.Enqueue(eintrag);
        return eintrag;
    }

    /// <summary>Vermerkt, dass die Nachricht jetzt wirklich hinausging; ab dann läuft die Frist.</summary>
    public void Gesendet(Eintrag eintrag)
    {
        ArgumentNullException.ThrowIfNull(eintrag);
        var jetzt = zeit.GetTimestamp();
        lock (_sperre)
            eintrag.GesendetUm = jetzt;
    }

    /// <summary>Nimmt eine Nachricht heraus, deren Senden gescheitert ist.</summary>
    public void Entfernen(Eintrag eintrag)
    {
        lock (_sperre)
        {
            var uebrige = _schlange.Where(e => !ReferenceEquals(e, eintrag)).ToList();
            _schlange.Clear();
            foreach (var uebrig in uebrige)
                _schlange.Enqueue(uebrig);
        }
    }

    /// <summary>Twitch hat die älteste Nachricht per NOTICE abgewiesen.</summary>
    public void AeltesteVerwerfen()
    {
        lock (_sperre)
            _schlange.TryDequeue(out _);
    }

    /// <summary>
    /// Ein USERSTATE mit <c>id</c> bestätigt die älteste Nachricht. Vorher fallen Nachrichten weg, deren Frist abgelaufen
    /// ist, weil Twitch sie still verworfen hat. Die Frist läuft erst ab dem Senden, denn die Senderate kann eine Nachricht
    /// bis zu 30 Sekunden zurückhalten.
    /// </summary>
    public Eintrag? Bestaetigen()
    {
        var jetzt = zeit.GetTimestamp();
        lock (_sperre)
        {
            while (_schlange.TryPeek(out var aeltester) && aeltester.GesendetUm is { } gesendetUm && zeit.GetElapsedTime(gesendetUm, jetzt) > frist)
                _schlange.Dequeue();
            return _schlange.TryDequeue(out var eintrag) ? eintrag : null;
        }
    }

    internal sealed class Eintrag(string text, string? antwortAuf)
    {
        public string Text { get; } = text;

        public string? AntwortAuf { get; } = antwortAuf;

        /// <summary>
        /// Monotoner Zeitstempel (<see cref="TimeProvider.GetTimestamp"/>), wann die Nachricht wirklich hinausging; null,
        /// solange sie noch an der Senderate wartet.
        /// </summary>
        /// <remarks>Nur unter der Sperre der Warteschlange lesen und schreiben.</remarks>
        public long? GesendetUm { get; set; }
    }
}
