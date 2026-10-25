using System.Globalization;
using System.Text;

namespace Cavea.Prototyp.Schattenplayer;

/// <summary>Ergebnis eines Laufs für einen Kanal.</summary>
internal sealed record Bericht(
    string Lauf,
    string Kanal,
    Optionen Optionen,
    double Minuten,
    string Sichtbarkeiten,
    double? LaufendAnteil,
    double? Fortschritt,
    double? Bildrate,
    string Hoehen,
    int MinuteWatched,
    int MinuteWatchedFremd,
    int Erwartet,
    string TwitchSah,
    bool? Angemeldet,
    int TrackingAnfragen,
    double RamMittel,
    double RamMax,
    string? PunkteAnfang,
    string? PunkteEnde,
    string Urteil)
{
    private const string CsvKopf =
        "lauf;kanal;modus;stumm;flags;minuten;sichtbarkeit;laufend_anteil;fortschritt;bildrate;hoehen;" +
        "minute_watched;erwartet_mindestens;twitch_meldet;angemeldet;tracking_anfragen;ram_mittel_mb;ram_max_mb;punkte_anfang;punkte_ende;urteil";

    public static Bericht Erstellen(string lauf, Optionen optionen, Schattenplayer player, TimeSpan dauer, IReadOnlyList<double> ram)
    {
        var messungen = player.Messungen;
        var intervalle = messungen.Zip(messungen.Skip(1))
            // Ohne Videohöhe zeigt die Seite kein Stream-Bild, etwa weil der Kanal offline ist.
            .Where(paar => paar.First.Hoehe > 0 && paar.Second.Hoehe > 0)
            .Select(paar => paar.Second.SeitVorher(paar.First))
            .Where(i => i.Video is not null)
            .ToList();

        double? laufend = intervalle.Count == 0 ? null : intervalle.Count(i => i.Video >= 0.5 * i.Wand) / (double)intervalle.Count;
        double? fortschritt = intervalle.Count == 0 ? null : intervalle.Sum(i => i.Video!.Value) / intervalle.Sum(i => i.Wand);
        var mitBildern = intervalle.Where(i => i.Bilder is not null).ToList();
        double? bildrate = mitBildern.Count == 0 ? null : mitBildern.Sum(i => i.Bilder!.Value) / mitBildern.Sum(i => i.Wand);

        // Die Seite kann nebenher weitere Player starten (andere channel_id); der Kanal selbst hat die meisten Ereignisse.
        var eigeneKanalId = player.Tracking.Ereignisse
            .GroupBy(e => e.KanalId)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault()?.Key;
        var ereignisse = player.Tracking.Ereignisse.Where(e => e.KanalId == eigeneKanalId).ToList();
        var fremd = player.Tracking.Ereignisse.Count - ereignisse.Count;
        // Der erste Ping kommt erst nach einer Minute Wiedergabe, Werbung und Laden kosten eine weitere.
        var erwartet = Math.Max(0, (int)Math.Floor(dauer.TotalMinutes) - 2);
        bool? angemeldet = ereignisse.Count == 0 ? null : ereignisse.Any(e => e.Angemeldet == true);

        var urteil = laufend switch
        {
            null => "kein Stream-Bild (Kanal offline oder Player nicht gestartet)",
            < 0.95 => "Wiedergabe gedrosselt",
            _ when ereignisse.Count < erwartet => "Wiedergabe ok, Tracking lückenhaft",
            _ => "OK",
        };

        return new Bericht(
            lauf,
            player.Kanal,
            optionen,
            dauer.TotalMinutes,
            string.Join('/', messungen.Select(m => m.Sichtbarkeit ?? "?").Distinct()),
            laufend,
            fortschritt,
            bildrate,
            string.Join('/', messungen.Where(m => m.Hoehe > 0).Select(m => m.Hoehe).Distinct()),
            ereignisse.Count,
            fremd,
            erwartet,
            string.Join(" | ", ereignisse.Select(e => e.Kurzform).Distinct()),
            angemeldet,
            player.Tracking.TrackingAnfragen,
            ram.Count == 0 ? 0 : ram.Average(),
            ram.Count == 0 ? 0 : ram.Max(),
            messungen.FirstOrDefault(m => m.Punkte is not null)?.Punkte,
            messungen.LastOrDefault(m => m.Punkte is not null)?.Punkte,
            urteil);
    }

    public string AlsText()
    {
        var text = new StringBuilder();
        text.AppendLine($"=== {Kanal} – {Optionen.Kuerzel}, {Zahl(Minuten, "0.0")} min ===");
        text.AppendLine($"  Urteil:           {Urteil}");
        text.AppendLine($"  Sichtbarkeit:     {Sichtbarkeiten}  (aus Sicht der Seite)");
        text.AppendLine($"  Wiedergabe:       {Prozent(LaufendAnteil)} der Intervalle laufend, Fortschritt {Zahl(Fortschritt, "0.00")}x Echtzeit");
        text.AppendLine($"  Bildrate:         {Zahl(Bildrate, "0.0")} fps, Auflösung {(Hoehen.Length == 0 ? "?" : Hoehen + "p")}");
        text.AppendLine($"  minute-watched:   {MinuteWatched} (mindestens erwartet {Erwartet}), angemeldet: {Angemeldet switch { true => "ja", false => "nein", _ => "?" }}");
        if (MinuteWatchedFremd > 0)
            text.AppendLine($"                    dazu {MinuteWatchedFremd} von anderen Playern auf der Seite (siehe Log)");
        text.AppendLine($"  Twitch meldet:    {(TwitchSah.Length == 0 ? "?" : TwitchSah)}");
        text.AppendLine($"  Tracking-POSTs:   {TrackingAnfragen}");
        text.AppendLine($"  RAM (alle WebView2-Prozesse): Mittel {RamMittel:0} MB, Max {RamMax:0} MB");
        if (PunkteAnfang is not null || PunkteEnde is not null)
            text.AppendLine($"  Kanalpunkte:      {PunkteAnfang ?? "?"} -> {PunkteEnde ?? "?"}");
        return text.ToString();
    }

    public void AnZusammenfassungAnhaengen(string datei)
    {
        var neu = !File.Exists(datei);
        using var schreiber = new StreamWriter(datei, append: true);
        if (neu) schreiber.WriteLine(CsvKopf);
        string[] felder =
        [
            Lauf, Kanal, Optionen.ModusName, Optionen.StummName, Optionen.FlagsName, Zahl(Minuten, "0.0"), Sichtbarkeiten,
            Zahl(LaufendAnteil, "0.00"), Zahl(Fortschritt, "0.00"), Zahl(Bildrate, "0.0"), Hoehen,
            MinuteWatched.ToString(CultureInfo.InvariantCulture), Erwartet.ToString(CultureInfo.InvariantCulture),
            TwitchSah.Replace(';', ','), Angemeldet switch { true => "ja", false => "nein", _ => "" }, TrackingAnfragen.ToString(CultureInfo.InvariantCulture),
            Zahl(RamMittel, "0"), Zahl(RamMax, "0"), (PunkteAnfang ?? "").Replace(';', ','), (PunkteEnde ?? "").Replace(';', ','), Urteil,
        ];
        schreiber.WriteLine(string.Join(';', felder));
    }

    private static string Zahl(double? wert, string format) => wert?.ToString(format, CultureInfo.InvariantCulture) ?? "?";

    private static string Prozent(double? wert) => wert is null ? "?" : $"{wert * 100:0} %";
}
