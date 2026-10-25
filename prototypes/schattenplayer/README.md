# Prototyp: Schattenplayer

Prüft das offene Risiko aus [ADR 0002](../../docs/adr/0002-schattenplayer-statt-inoffizieller-api.md): Läuft eine verborgene, stumme Twitch-Kanalseite in WebView2 zuverlässig weiter, und erfasst Twitch dabei Watchtime?

Wegwerfcode. Er gehört nicht in die eigentliche App, nur die Erkenntnisse.

## Was gemessen wird

Alle 15 Sekunden pro Kanal:

- **Seite**: `document.visibilityState`, ob das Video läuft, Fortschritt von `currentTime` gegenüber der Uhr, dekodierte Bilder, Auflösung.
- **Twitch selbst**: Über das DevTools-Protokoll werden die Tracking-Ereignisse mitgelesen, die Twitchs Player abschickt. `minute-watched` ist das Ereignis, an dem Watchtime, Streaks und Kanalpunkte hängen. Es enthält, wie Twitch den Player sieht: `hidden`, `muted`, `player_state`, `quality`. Das erste Ereignis eines Laufs wird vollständig als JSON gespeichert.
- **RAM**: Summe aller WebView2-Prozesse der Umgebung (Arbeitssatz und privat).

Pro Lauf entstehen in `ergebnisse/` eine CSV mit allen Messungen, ein Log, ein Bildschirmfoto der Seite am Ende und eine Zeile in `zusammenfassung.csv`.

## Varianten

| Option | Werte | Bedeutung |
|---|---|---|
| `--modus` | `sichtbar` | normales Fenster, Vergleichswert |
| | `versteckt` | Fenster nie gezeigt, WebView2 meldet sich unsichtbar (Verhalten des WPF-Steuerelements) |
| | `versteckt-aktiv` | Fenster nie gezeigt, WebView2 meldet sich trotzdem sichtbar (`IsVisible = true`) |
| | `ausserhalb` | rahmenloses Fenster bei -20000/-20000, ohne Taskleiste |
| `--stumm` | `webview` | WebView2 unterdrückt den Ton (`IsMuted`), Twitch spielt „laut“ |
| | `player` | Twitchs Player ist stummgeschaltet |
| `--flags` | `an` / `aus` | Chromium-Drosselung für Hintergrund und verdeckte Fenster abschalten |
| `--chat` | `offen` / `eingeklappt` | Chat-Spalte der Kanalseite offen oder eingeklappt |

Qualität 160p und eingeklappter Chat werden über Twitchs eigene `localStorage`-Einträge gesetzt (`video-quality`, `TwitchCache:Layout` mit `isRightColumnClosedByUserAction`). Mit eingeklapptem Chat rendert die Seite keine Chatzeilen.

## Benutzung

Voraussetzung: .NET 10 SDK, WebView2-Runtime.

```powershell
dotnet build -c Release
.\bin\Release\net10.0-windows\Schattenplayer.exe --kanal <kanal> --modus versteckt-aktiv --minuten 10
```

Mehrere Kanäle gleichzeitig: `--kanal a,b`. Abbrechen mit Strg+C, dann wird trotzdem ausgewertet.

Alle Varianten nacheinander (8 Läufe à `-Minuten`):

```powershell
.\matrix.ps1 -Kanal <kanal> -Minuten 10
```

Der Kanal muss die ganze Zeit live sein.

### Mit Twitch-Konto

Ohne Login zählt Twitch zwar `minute-watched`, vergibt aber keine Kanalpunkte. Für den vollständigen Test einmal anmelden:

```powershell
.\bin\Release\net10.0-windows\Schattenplayer.exe --login
```

Im Fenster anmelden, den Cookie-Banner nach Wunsch beantworten und das Fenster schließen. Das Profil liegt unter `%LOCALAPPDATA%\Cavea\Prototyp\WebView2` und gilt für alle weiteren Läufe. Danach zeigt die Auswertung `angemeldet: ja`. Ob Kanalpunkte und Watchtime wirklich ankommen, prüfst du am besten im normalen Browser auf der Kanalseite.

## Ergebnisse (WebView2 155, ohne Login, `--stumm webview`, ohne Flags)

| Datum | Variante | Kanäle | Dauer | Seite | Wiedergabe | minute-watched | Twitch meldet |
|---|---|---|---|---|---|---|---|
| 23.10. | `versteckt` | 1 | 2,5 min | hidden | startet gar nicht (pausiert, 0p) | 0 | – |
| 23.10. | `versteckt-aktiv` | 1 | 3 min | visible | 100 %, 30 fps, 160p | 3 | hidden=nein, muted=nein, Playing, 160p |
| 23.10. | `versteckt-aktiv` | 2 | 2,5 min | visible | beide 100 % | je 2 | wie oben |
| 24.10. | `versteckt-aktiv` | 2 (nooreax, fabo) | 10 min | visible | beide 100 %, 30 fps, 160p, ohne Aussetzer | je 10, lückenlos | wie oben |

- **Der Schattenplayer trägt.** Ein verborgener Player mit `IsVisible = true` läuft über 10 Minuten ohne jede Drosselung. Twitch zählt jede Minute und hält ihn für sichtbar, laut und spielend. Die Chromium-Flags sind dafür nicht nötig.
- **Die App muss den `CoreWebView2Controller` selbst führen.** Meldet sich die WebView2 als unsichtbar, wie es das WPF-Steuerelement bei verstecktem Fenster von selbst tut, startet Twitchs Player gar nicht.
- **`IsMuted` von WebView2 bleibt für Twitch unsichtbar** (`muted=nein`).
- **Der RAM-Bedarf ist deutlich höher als ursprünglich in ADR 0002 angenommen.** Privat gemessen, über alle WebView2-Prozesse:
  - ein Player auf einem mittelgroßen Kanal: rund 640 MB
  - zwei Player auf großen Kanälen (je 13.000–24.000 Zuschauer): im Mittel rund 1.530 MB, Spitze 2.030 MB, ohne Anstieg über die Zeit
  - pro Player also eher 600–750 MB statt 200–300 MB
- **Mutmaßlicher Hauptgrund:** Die Kanalseite lädt den kompletten, laufenden Chat mit (siehe Bildschirmfoto im Ergebnisordner).

### Chat eingeklappt (25.10., nooreax und fabo, je 5 min direkt hintereinander)

| Chat | Chatzeilen | RAM privat Mittel / Max | RAM Arbeitssatz Mittel | minute-watched | Twitch meldet |
|---|---|---|---|---|---|
| offen | bis 148 | 1.654 / 1.890 MB | 1.899 MB | je 5 | hidden=nein, muted=nein, Playing, 160p |
| eingeklappt | 0 | 1.168 / 1.619 MB | 1.410 MB | je 5 | wie oben |

- **Der eingeklappte Chat spart rund 490 MB für zwei Player, knapp 30 %**, und Twitch zählt unverändert.
- **Pro Player bleiben rund 580 MB.** Das ist weiterhin etwa das Doppelte der ursprünglichen Schätzung. ADR 0002 ist inzwischen auf die gemessenen Werte korrigiert.
- **Nebenbefund bei offenem Chat:** Die Seite startete einmal kurz einen zweiten, stummen Player in 360p mit eigenem `minute-watched`. Er hatte einen eigenen Minutenzähler und tauchte bei eingeklapptem Chat nicht auf. Seitdem trennt die Auswertung die Ereignisse nach `channel_id` und weist fremde gesondert aus.

Offen:
- Ein Lauf mit Login, damit gezeigt ist, dass auch Kanalpunkte ankommen.
