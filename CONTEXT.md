# Cavea

Eigenständige Windows-App zum Schauen von Twitch-Streams mit eingebettetem Player und eigenem Chat in einem Fenster. Ersetzt das Gespann aus mpv und Chatterino und erhält dabei Watchtime, Watch Streaks und Kanalpunkte.

## Sprache

### Fenster und Anordnung

**Stream-Tab**:
Ein geöffneter Twitch-Stream innerhalb des App-Fensters; mehrere Stream-Tabs können offen sein, einer davon ist im Vordergrund.
_Vermeiden_: Stack, Player-Fenster

**Chat-Bereich**:
Der Teil des App-Fensters, der den Chat zeigt; er ist an eine Seite des Streams angedockt und bewegt sich immer mit dem Fenster.
_Vermeiden_: Chat-Fenster, Sidebar

**Andockseite**:
Die Seite (links, rechts, oben, unten), an der der Chat-Bereich am Stream sitzt.

**Chat-Tab**:
Ein geöffneter Kanal-Chat innerhalb des Chat-Bereichs; kann einen anderen Kanal zeigen als der Stream-Tab im Vordergrund. Der Chat folgt dem Stream, der Stream nie dem Chat.

**Multiview**:
Ein Stream-Tab, der mehrere Streams gleichzeitig als Kacheln zeigt; entsteht durch Zusammenziehen von Stream-Tabs, ein Stream ist entweder eigener Tab oder Kachel.
_Vermeiden_: Splitscreen, Grid

**Fokus-Layout**:
Multiview-Anordnung mit einem großen Stream und kleinen Kacheln daneben; Standard.

**Raster-Layout**:
Multiview-Anordnung mit gleich großen Kacheln.

**Ausgewählte Kachel**:
Die Kachel im Multiview, die Ton hat und deren Chat der Chat-Bereich zeigt.

### Twitch

**Kanal**:
Ein Twitch-Account, der streamt; Bezugspunkt für Stream, Chat, Watchtime und Kanalpunkte.
_Vermeiden_: Streamer, Channel

**Schattenplayer**:
Eine unsichtbare, stumme Instanz der offiziellen Twitch-Kanalseite in niedrigster Qualität, die nur dazu dient, dass Twitch Watchtime, Watch Streaks und Kanalpunkte erfasst.
_Vermeiden_: Hintergrund-Tab, Miner

**Tracking-Platz**:
Einer von zwei Plätzen für Schattenplayer; mehr als zwei Streams gleichzeitig erfasst Twitch ohnehin nicht.

**Vordergrund-Platz**:
Platz 1; gehört standardmäßig dem Stream im Vordergrund und lässt sich abschalten, dann geht er wie Platz 2 nach Rangfolge.

**Kanalliste**:
Die in der App gespeicherten Kanäle, von denen nur die gerade live laufenden angezeigt werden.
_Vermeiden_: Favoriten, Follows

**Autostart**:
Eigenschaft eines Kanals der Kanalliste: Geht er live, öffnet Cavea seinen Stream als Stream-Tab im Hintergrund, auf Wunsch stumm. Zählt nur das Live-Gehen, das Cavea selbst beobachtet.
_Vermeiden_: Autostart für den Start von Cavea mit Windows; das heißt „Mit Windows starten“.

**Rangfolge**:
Die Reihenfolge der Kanalliste; sie bestimmt, wer bei Konkurrenz einen Tracking-Platz bekommt. Tracking gibt es nur für offene Stream-Tabs.

**Session-Vorrang**:
Das Anheften von Platz 1 an einen bestimmten Stream für die laufende Sitzung; schlägt Vordergrund und Rangfolge.

### Yamtrack

**Yamtrack-Sitzung**:
Zusammenhängende Wiedergabe eines Kanals in einem Stream-Tab oder einer Kachel, deren gesehene Minuten Cavea kumulativ an Yamtrack meldet. Jeder Player zählt für sich, unabhängig von Tracking-Plätzen; neue Sitzung bei neuem Öffnen, neuem Stream oder nach mehr als 30 Minuten Pause.
_Vermeiden_: Scrobble-Session, Watch-Session
