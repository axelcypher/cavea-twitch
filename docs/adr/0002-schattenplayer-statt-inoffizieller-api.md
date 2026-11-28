# Schattenplayer statt inoffizieller Twitch-API für Watchtime, Streaks und Kanalpunkte

Die offizielle Twitch-API bietet Zuschauern weder Watchtime noch Watch Streaks noch das Einlösen von Kanalpunkten; mpv und Chat-Verbindungen zählen für Twitch nicht als Zuschauen. Wir öffnen deshalb pro getracktem Stream unsichtbar und stumm die echte Twitch-Kanalseite in WebView2 in niedrigster Qualität (Schattenplayer), damit Twitchs eigener Player die Erfassung übernimmt. Gesehen und gehört wird weiterhin über mpv. Eingelöst wird über das offizielle Twitch-Popout, das die App bei Bedarf einblendet.

Die App führt den `CoreWebView2Controller` des Schattenplayers selbst: Sein Fenster wird nie gezeigt, der Controller meldet sich aber als sichtbar (`IsVisible = true`). Den Ton unterdrückt WebView2 (`IsMuted`), nicht Twitchs Player. Qualität 160p und eingeklappte Chat-Spalte setzt die App vor dem Laden über Twitchs eigene `localStorage`-Einträge (`video-quality`, `TwitchCache:Layout`).

## Verworfene Optionen

- **Inoffizielle API** (interne GraphQL-Schnittstelle und minute-watched-Meldungen, wie bei Channel-Points-Minern): schlanker, aber Verstoß gegen die Nutzungsbedingungen, bricht bei Twitch-Änderungen ohne Vorwarnung, und das Einlösen ist außerhalb des Browsers eventuell gar nicht machbar. Bleibt als Rückfalloption, falls der Schattenplayer nicht zuverlässig läuft.
- **Eingebetteter Player auf eigener Seite**: Twitch vergibt dafür keine Punkte.
- **WPF-Steuerelement `WebView2` in einem versteckten Fenster**: Es meldet sich dann als unsichtbar, die Seite ist `hidden`, und Twitchs Player startet gar nicht erst.

## Folgen

- Das Risiko, dass Chromium stumme, unsichtbare Videos drosselt oder pausiert, ist für diesen Aufbau ausgeräumt. Der Prototyp (`prototypes/schattenplayer`) ließ zwei Schattenplayer gleichzeitig 10 Minuten lang laufen, ohne Login und ohne zusätzliche Chromium-Flags. Ergebnis:
  - Die Wiedergabe lief lückenlos mit 30 fps in 160p.
  - Twitch meldete jede Minute ein `minute-watched`.
  - Twitchs Player gab sich dabei selbst als nicht versteckt, nicht stumm und spielend aus.
- Der Prototyp lief vor den Augen des Nutzers. Im Alltag läuft Cavea oft unbeachtet im Hintergrund: mit Windows gestartet, das Fenster von Tessera auf einem eigenen Desktop versteckt, der Bildschirm vielleicht gesperrt. Damit Chromium die Schattenplayer dann nicht doch als verdeckt einstuft und drosselt, startet das Web-Profil die Umgebung mit den Drosselungs-Schaltern aus dem Prototyp (`--disable-background-timer-throttling`, `--disable-backgrounding-occluded-windows`, `--disable-renderer-backgrounding`, `--disable-features=CalculateNativeWinOcclusion,IntensiveWakeUpThrottling,BackgroundVideoTrackOptimization,BackgroundVideoPauseOptimization`). Zusätzlich meldet die Kanalseite sich gegenüber Twitchs Skripten immer als sichtbar (`document.visibilityState`, `document.hidden`, `visibilitychange` wird geschluckt). Die Schalter gelten für das ganze Web-Profil, also auch für Anmeldung und Kanalpunkte-Popout. Zählt ein Schattenplayer nicht, steht im Log, wie Chromium die Seite wirklich einstuft und ob das Video läuft.
- Jeder Schattenplayer kostet rund 600 MB RAM, mit offenem Chat 750 bis 830 MB. Gemessen ist das privat, über alle WebView2-Prozesse und auf großen Kanälen; die frühere Schätzung von 200 bis 300 MB war zu niedrig. Die zwei Tracking-Plätze zusammen kosten damit gut 1 GB. Die Anzahl bleibt auf zwei begrenzt.
- Bei offenem Chat startet die Kanalseite gelegentlich einen zweiten, fremden Player mit eigenem `minute-watched`. Auch deshalb bleibt der Chat eingeklappt.
- Noch nicht belegt: dass mit Login Kanalpunkte und Watch Streaks tatsächlich gutgeschrieben werden. Der Prototyp lief bisher nur anonym.
- Für Chat und Live-Status braucht die App einen zweiten, getrennten Login über die offizielle API.
