namespace Cavea.App.Themen;

/// <summary>
/// Liniensymbole im Lucide-Stil als Pfaddaten (viewBox 0 0 24 24, nur Kontur). <see cref="SymbolBild"/> zeichnet sie mit
/// Strich 1,75 und runden Enden in der Schriftfarbe; Knöpfe mit <c>Content="{x:Static t:Symbole.X}"</c> zeigen sie über
/// <see cref="SymbolVorlagenWahl"/> (Stile <c>SymbolKnopf</c>, <c>FensterKnopf</c>, <c>SymbolUmschalter</c> und jeder Knopf).
/// </summary>
/// <remarks>
/// Formen aus der Symbolsammlung des Designsystems „Latinum Glas“ (eigene Nachzeichnung im Stil von Lucide), Kreise und
/// Rechtecke in Pfade umgerechnet. Die Pfade nutzen nur ausdrückliche Befehle mit Trennzeichen, damit WPF sie sicher
/// liest; <c>SymboleTests</c> prüft jedes Symbol.
/// </remarks>
public static class Symbole
{
    /// <summary>Plus: Kanal oder Chat öffnen, Gespräch beginnen.</summary>
    public const string Hinzufuegen = "M12,5 v14 M5,12 h14";

    /// <summary>Kreuz: Tab, Kachel oder Leiste schließen.</summary>
    public const string Schliessen = "M7,7 l10,10 M17,7 L7,17";

    /// <summary>Zahnrad: Einstellungen.</summary>
    public const string Einstellungen = "M9,12 A3,3 0 1 0 15,12 A3,3 0 1 0 9,12 Z M12,2.5 v3 M12,18.5 v3 M4.6,4.6 l2.1,2.1 M17.3,17.3 l2.1,2.1 M2.5,12 h3 M18.5,12 h3 M4.6,19.4 l2.1,-2.1 M17.3,6.7 l2.1,-2.1";

    /// <summary>Brief: Flüstern.</summary>
    public const string Nachricht = "M5,5 H19 A2,2 0 0 1 21,7 V17 A2,2 0 0 1 19,19 H5 A2,2 0 0 1 3,17 V7 A2,2 0 0 1 5,5 Z M3,7 l9,6 l9,-6";

    /// <summary>Stecknadel: Platz 1 anheften.</summary>
    public const string Anheften = "M9,4 h6 l-1,6 l4,4 H6 l4,-4 Z M12,14 v6";

    /// <summary>Durchgestrichene Stecknadel: Anheftung aufheben.</summary>
    public const string Abheften = "M9,4 h6 l-1,6 l4,4 H6 l4,-4 Z M12,14 v6 M4,4 l16,16";

    /// <summary>Kreispfeile: Stream neu laden.</summary>
    public const string NeuLaden = "M20,11 a8,8 0 0 0 -14.9,-3 M4,4 v4 h4 M4,13 a8,8 0 0 0 14.9,3 M20,20 v-4 h-4";

    /// <summary>Papierflieger: Nachricht senden.</summary>
    public const string Senden = "M4,12 l16,-8 l-6,16 l-2,-7 Z";

    /// <summary>Stern: Abo und andere Hinweise im Chat.</summary>
    public const string Stern = "M12,3 l2.8,5.7 l6.2,0.9 l-4.5,4.4 l1,6.2 L12,17.3 L6.5,20.2 l1,-6.2 L3,9.6 l6.2,-0.9 Z";

    /// <summary>Ecken nach außen: Vollbild einschalten.</summary>
    public const string Vollbild = "M4,9 V4 h5 M20,9 V4 h-5 M4,15 v5 h5 M20,15 v5 h-5";

    /// <summary>Ecken nach innen: Vollbild beenden.</summary>
    public const string VollbildBeenden = "M9,4 v5 H4 M15,4 v5 h5 M4,15 h5 v5 M20,15 h-5 v5";

    /// <summary>Winkel nach oben: in der Rangfolge nach oben.</summary>
    public const string Hoch = "M6,15 l6,-6 l6,6";

    /// <summary>Winkel nach unten: in der Rangfolge nach unten, Auswahlliste aufklappen.</summary>
    public const string Runter = "M6,9 l6,6 l6,-6";

    /// <summary>Papierkorb: aus der Kanalliste entfernen.</summary>
    public const string Loeschen = "M4,7 h16 M10,11 v6 M14,11 v6 M6,7 l1,13 a1,1 0 0 0 1,1 h8 a1,1 0 0 0 1,-1 l1,-13 M9,7 V4 h6 v3";

    /// <summary>Durchgestrichener Lautsprecher: stumm.</summary>
    public const string Stumm = "M4,9 v6 h4 l5,4 V5 L8,9 Z M17,10 l4,4 M21,10 l-4,4";

    /// <summary>Lautsprecher: Ton an.</summary>
    public const string Lautstaerke = "M4,9 v6 h4 l5,4 V5 L8,9 Z M17,9 a4,4 0 0 1 0,6";

    /// <summary>Smiley: Emote-Auswahl.</summary>
    public const string Emoji = "M4,12 A8,8 0 1 0 20,12 A8,8 0 1 0 4,12 Z M9,10 h0.01 M15,10 h0.01 M9,15 a4,4 0 0 0 6,0";

    /// <summary>Vier Kacheln: Raster-Layout, Multiview.</summary>
    public const string Raster = "M4.5,3 H8.5 A1.5,1.5 0 0 1 10,4.5 V8.5 A1.5,1.5 0 0 1 8.5,10 H4.5 A1.5,1.5 0 0 1 3,8.5 V4.5 A1.5,1.5 0 0 1 4.5,3 Z M15.5,3 H19.5 A1.5,1.5 0 0 1 21,4.5 V8.5 A1.5,1.5 0 0 1 19.5,10 H15.5 A1.5,1.5 0 0 1 14,8.5 V4.5 A1.5,1.5 0 0 1 15.5,3 Z M4.5,14 H8.5 A1.5,1.5 0 0 1 10,15.5 V19.5 A1.5,1.5 0 0 1 8.5,21 H4.5 A1.5,1.5 0 0 1 3,19.5 V15.5 A1.5,1.5 0 0 1 4.5,14 Z M15.5,14 H19.5 A1.5,1.5 0 0 1 21,15.5 V19.5 A1.5,1.5 0 0 1 19.5,21 H15.5 A1.5,1.5 0 0 1 14,19.5 V15.5 A1.5,1.5 0 0 1 15.5,14 Z";

    /// <summary>Große Kachel mit Spalte: Fokus-Layout, zur großen Kachel machen.</summary>
    public const string Fokus = "M5,4 H19 A2,2 0 0 1 21,6 V18 A2,2 0 0 1 19,20 H5 A2,2 0 0 1 3,18 V6 A2,2 0 0 1 5,4 Z M15,4 v16 M15,12 h6";

    /// <summary>Sprechblase: Chat ein- oder ausblenden.</summary>
    public const string Chat = "M4,5 h16 v11 H9 l-5,4 Z";

    /// <summary>Pfeil aus dem Rahmen: Kachel aus dem Multiview lösen.</summary>
    public const string Loesen = "M14,4 h6 v6 M20,4 l-9,9 M18,14 v5 a1,1 0 0 1 -1,1 H5 a1,1 0 0 1 -1,-1 V7 a1,1 0 0 1 1,-1 h5";

    /// <summary>Antwortpfeil: Antwortmodus.</summary>
    public const string Antworten = "M9,7 L4,12 l5,5 M4,12 h11 a5,5 0 0 1 5,5 v2";

    /// <summary>Liste: Kanalliste verwalten.</summary>
    public const string Liste = "M8,6 h13 M8,12 h13 M8,18 h13 M3,6 h0.01 M3,12 h0.01 M3,18 h0.01";

    /// <summary>Seitenleiste: Seitenleiste ein- oder ausklappen.</summary>
    public const string Menue = "M5,4 H19 A2,2 0 0 1 21,6 V18 A2,2 0 0 1 19,20 H5 A2,2 0 0 1 3,18 V6 A2,2 0 0 1 5,4 Z M9,4 v16";

    /// <summary>Warndreieck: Hinweisleiste.</summary>
    public const string Warnung = "M12,3 L2,20 h20 Z M12,10 v4 M12,17 h0.01";

    /// <summary>Fenster mit Leiste rechts: Andockseite des Chats wählen.</summary>
    public const string Andocken = "M5,4 H19 A2,2 0 0 1 21,6 V18 A2,2 0 0 1 19,20 H5 A2,2 0 0 1 3,18 V6 A2,2 0 0 1 5,4 Z M15,4 v16";

    /// <summary>Drei Punkte: weitere Aktionen, wenn die Leiste zu schmal ist.</summary>
    public const string Mehr = "M4,12 A1,1 0 1 0 6,12 A1,1 0 1 0 4,12 Z M11,12 A1,1 0 1 0 13,12 A1,1 0 1 0 11,12 Z M18,12 A1,1 0 1 0 20,12 A1,1 0 1 0 18,12 Z";

    /// <summary>Fensterknopf Minimieren.</summary>
    public const string FensterMinimieren = "M6,12 h12";

    /// <summary>Fensterknopf Maximieren.</summary>
    public const string FensterMaximieren = "M7.5,6 H16.5 A1.5,1.5 0 0 1 18,7.5 V16.5 A1.5,1.5 0 0 1 16.5,18 H7.5 A1.5,1.5 0 0 1 6,16.5 V7.5 A1.5,1.5 0 0 1 7.5,6 Z";

    /// <summary>Fensterknopf Wiederherstellen (bei maximiertem Fenster).</summary>
    public const string FensterWiederherstellen = "M6.5,8 H14.5 A1.5,1.5 0 0 1 16,9.5 V17.5 A1.5,1.5 0 0 1 14.5,19 H6.5 A1.5,1.5 0 0 1 5,17.5 V9.5 A1.5,1.5 0 0 1 6.5,8 Z M8,8 V6.5 A1.5,1.5 0 0 1 9.5,5 h8 A1.5,1.5 0 0 1 19,6.5 v8 a1.5,1.5 0 0 1 -1.5,1.5 H16";

    /// <summary>Fensterknopf Schließen.</summary>
    public const string FensterSchliessen = "M7,7 l10,10 M17,7 L7,17";

    /// <summary>Haken: gewählter Menüeintrag, Kontrollkästchen.</summary>
    public const string Haken = "M5,12 l5,5 l9,-10";

    /// <summary>Winkel nach rechts: Untermenü.</summary>
    public const string Weiter = "M9,6 l6,6 l-6,6";

    /// <summary>Lupe: Suchfeld.</summary>
    public const string Suchen = "M4,11 A7,7 0 1 0 18,11 A7,7 0 1 0 4,11 Z M20,20 l-3.5,-3.5";

    /// <summary>Kreis mit i: Hinweis.</summary>
    public const string Info = "M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 Z M12,11 v5 M12,8 h0.01";

    /// <summary>Kreis mit Kreuz: Fehlermeldung.</summary>
    public const string Fehler = "M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 Z M9,9 l6,6 M15,9 l-6,6";

    /// <summary>Kreis mit Haken: Erfolgsmeldung.</summary>
    public const string Erfolg = "M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 Z M8,12 l3,3 l5,-6";

    /// <summary>Pfeil aus dem Rahmen: im Browser öffnen (Kanal auf Twitch, Link).</summary>
    public const string Extern = "M14,4 h6 v6 M20,4 l-9,9 M18,14 v5 a1,1 0 0 1 -1,1 H5 a1,1 0 0 1 -1,-1 V7 a1,1 0 0 1 1,-1 h5";

    /// <summary>Zwei Blätter: Text kopieren.</summary>
    public const string Kopieren = "M10,8 H19 A2,2 0 0 1 21,10 V19 A2,2 0 0 1 19,21 H10 A2,2 0 0 1 8,19 V10 A2,2 0 0 1 10,8 Z M16,8 V5 a2,2 0 0 0 -2,-2 H5 a2,2 0 0 0 -2,2 v9 a2,2 0 0 0 2,2 h3";

    /// <summary>At-Zeichen: Nutzer erwähnen.</summary>
    public const string Erwaehnen = "M8,12 A4,4 0 1 0 16,12 A4,4 0 1 0 8,12 Z M16,12 v1.5 a2.5,2.5 0 0 0 5,0 V12 a9,9 0 1 0 -4,7.5";

    /// <summary>Person: Nutzerkarte, Anmeldung.</summary>
    public const string Nutzer = "M8,8 A4,4 0 1 0 16,8 A4,4 0 1 0 8,8 Z M4,21 a8,8 0 0 1 16,0";

    /// <summary>Zwei Personen: Zuschauerzahl.</summary>
    public const string Zuschauer = "M5.5,8 A3.5,3.5 0 1 0 12.5,8 A3.5,3.5 0 1 0 5.5,8 Z M2,20 a7,7 0 0 1 14,0 M16,4.5 a3.5,3.5 0 0 1 0,7 M18,13.5 a7,7 0 0 1 4,6.5";

    /// <summary>Edelstein: Kanalpunkte.</summary>
    public const string Kanalpunkte = "M6,3 h12 l4,6 l-10,12 L2,9 Z M2,9 h20 M12,21 L8,9 l4,-6 l4,6 Z";

    /// <summary>Auge: Tracking (Twitch erfasst den Stream).</summary>
    public const string Tracking = "M2,12 s4,-7 10,-7 s10,7 10,7 s-4,7 -10,7 S2,12 2,12 Z M9,12 A3,3 0 1 0 15,12 A3,3 0 1 0 9,12 Z";

    /// <summary>Fernseher: kein Stream geöffnet.</summary>
    public const string Fernseher = "M4,5 H20 A2,2 0 0 1 22,7 V16 A2,2 0 0 1 20,18 H4 A2,2 0 0 1 2,16 V7 A2,2 0 0 1 4,5 Z M8,21 h8 M7,2 l5,3 l5,-3";

    /// <summary>Dreieck: Wiedergabe.</summary>
    public const string Abspielen = "M7,4 v16 l13,-8 Z";

    /// <summary>Pfeil nach unten auf Linie: Updates.</summary>
    public const string Herunterladen = "M12,4 v11 M7,10 l5,5 l5,-5 M5,20 h14";

    /// <summary>Schlüssel: Zugangsdaten.</summary>
    public const string Schluessel = "M4,15 A4,4 0 1 0 12,15 A4,4 0 1 0 4,15 Z M11,12 l9,-9 M17,6 l3,3 M15,8 l2,2";

    /// <summary>Uhr: Wartezeit, zuletzt gesehen.</summary>
    public const string Uhr = "M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 Z M12,7 v5 l3,2";

    /// <summary>Geschenk: Bonus abholen, verschenktes Abo.</summary>
    public const string Geschenk = "M4,8 H20 A1,1 0 0 1 21,9 V12 A1,1 0 0 1 20,13 H4 A1,1 0 0 1 3,12 V9 A1,1 0 0 1 4,8 Z M5,13 v8 h14 v-8 M12,8 v13 M12,8 S10,3 7.5,4.5 S9,8 12,8 Z M12,8 s2,-5 4.5,-3.5 S15,8 12,8 Z";

    /// <summary>Sechs Punkte: Griff zum Umsortieren.</summary>
    public const string Ziehen = "M9,6 h0.01 M15,6 h0.01 M9,12 h0.01 M15,12 h0.01 M9,18 h0.01 M15,18 h0.01";
}
