# Architektur

Grundlage sind [CONTEXT.md](../CONTEXT.md) (Fachbegriffe) und die ADRs in [docs/adr](adr).

## Projekte

| Projekt | Ziel | Inhalt |
|---|---|---|
| `src/Cavea.Core` | `net10.0` | Fachlogik und Twitch-Anbindung ohne WPF/Windows: Kanalliste, Tracking-Planung, Einstellungen, Device-Code-Anmeldung, Helix, IRC-Chat, EventSub-Flüstern, Emote-Anbieter (7TV, BTTV, FFZ), Nachrichtenzerlegung, Yamtrack-Scrobbling (Minuten je Player, Sitzungen, Warteschlange, API-Client), Updater (GitHub-Releases, Prüfplan, Download und Prüfsumme) |
| `src/Cavea.Wiedergabe` | `net10.0-windows` | Eingebetteter mpv (libmpv, `MpvHost` als HwndHost), Streamlink-Unterprozesse, Schattenplayer und gemeinsames WebView2-Profil |
| `src/Cavea.App` | `net10.0-windows`, WinExe | WPF-Oberfläche (MVVM mit CommunityToolkit.Mvvm), Kompositionswurzel (Generic Host), DPAPI-Zugangsspeicher, Logging (Serilog), Windows-Teil des Updaters (Rückfrage, MSI-Erkennung, msiexec) |
| `tests/*` | | xUnit v3 je Projekt; `dotnet test --solution Cavea.slnx` (Microsoft.Testing.Platform laut `global.json`) |

Abhängigkeiten nur in Pfeilrichtung: `App → Wiedergabe → Core`, `App → Core`.

## Verträge

Die öffentlichen Schnittstellen stehen in eigenen Dateien und ändern sich nur bewusst:

- `Cavea.Core/Kanaele/*`: `Kanal`, `LiveStatus`, `IKanalliste`, `ILiveStatusDienst`, `IKanalAufloeser`, `KanalEingabe` (Name oder Adresse → Login)
- Startbefehl und Kanal-Weitergabe (Schnittstelle zu Scry): `Cavea.exe --kanal <login>` (`Cavea.App/Start/Startbefehl`) und die Pipe `Cavea.Kanal.<SID>.<Sitzung>` mit Zeilen `kanal <login>\n` (`Cavea.App/Start/KanalWeitergabe`)
- `Cavea.Core/Tracking/Tracking.cs`: `TrackingLage`, `TrackingZuteilung`, `ITrackingPlaner`
- `Cavea.Core/Einstellungen/Einstellungen.cs`: `Einstellungen`, `IEinstellungen`
- `Cavea.Core/Twitch/*`: `ITwitchAnmeldung`, `IZugangsSpeicher`, `IHelixClient`, `IProfilbilder`, Fehlertypen
- `Cavea.Core/Chat/*`: Chat-Ereignisse, Fragmente, `IChatDienst`, `IFluesterDienst`
- `Cavea.Core/Emotes/Emote.cs`: `Emote`, `IEmoteAnbieter`
- `Cavea.Core/Yamtrack/Schnittstellen.cs`: `Abspielstelle`, `ScrobbleBericht`, `IYamtrackClient`, `IYamtrackTokenSpeicher`, `IYamtrackScrobbler`; der Datenaustausch folgt dem API-Vertrag „Twitch-Watchtime“ von yamtrack-plus (`POST /api/tracker/v1/scrobble`, `GET /api/tracker/v1/me`)
- `Cavea.Core/Anmeldedaten/*`: `IAnmeldedaten`, `IAnmeldedatenSchreiber` (Windows-Tresor, umgesetzt in `Cavea.App/Infrastruktur/WindowsAnmeldedaten`), `Zugangstabelle` (Standardpfade), `VaultQuelle`, `Zugangsverweis`, `Zugangsvorgaben`, `AppListe` (Format der App-Liste aller Latinum-Apps)
- `Cavea.Core/Updates/*`: `IUpdateDienst`, `UpdateStatus`, `UpdateRelease`, `IUpdateHttp` (GitHub-Zugang), `IUpdateSystem` (Rückfrage, Release-Seite, msiexec; umgesetzt in `Cavea.App/Updates/WindowsUpdateSystem`); Asset-Namen und Grenzen in `UpdateQuelle`
- `Cavea.Wiedergabe/Stream/Schnittstellen.cs`: `IStreamWiedergabe`, `IStreamWiedergabeFabrik`
- `Cavea.Wiedergabe/Schattenplayer/Schnittstellen.cs`: `IWebProfil`, `ISchattenplayerVerwaltung`
- `Cavea.Wiedergabe/Mpv/IMpvFenster.cs`: Vertrag des `MpvHost`-Steuerelements

## Regeln

- **Sprache:** Fachbegriffe aus CONTEXT.md auf Deutsch (`StreamTab`, `ChatBereich`, `Kachel`, `Schattenplayer`, `TrackingPlatz` …), eigene Bezeichner ebenfalls deutsch wie im Prototyp; etablierte Technikbegriffe (Token, Emote, Badge, WebSocket, Helix, EventSub) bleiben. Oberfläche, Log- und Fehlermeldungen deutsch.
- **Threads:** Dienste aus Core und `IStreamWiedergabe` melden Ereignisse auf Hintergrund-Threads; die Oberfläche wechselt selbst per Dispatcher. WebView2 (`IWebProfil`, `ISchattenplayerVerwaltung`) nur auf dem UI-Thread.
- **Fehler:** Erwartbare Twitch-Fehler als `TwitchFehler`-Unterklassen mit nutzertauglicher Meldung; Netzwerkabbrüche führen zu automatischem Neuaufbau mit wachsendem Abstand, nicht zu Ausnahmen in der Oberfläche. Unerwartete Ausnahmen werden geloggt und als Fehlermeldung angezeigt, die App läuft weiter.
- **Geheimnisse:** Tokens nie loggen (`ToString` der Zugangstypen schwärzt sie), Zugang nur DPAPI-verschlüsselt speichern. Die Client-ID ist kein Geheimnis und steht in den Einstellungen.
- **Zeit:** `TimeProvider` injizieren statt `DateTime.Now`, damit Zeitlogik testbar ist.
- **HTTP:** `HttpClient` über `IHttpClientFactory`; Antworten mit `System.Text.Json` (Quellgeneratoren, wo es sich lohnt).
- **Ressourcen:** Unterprozesse (Streamlink) hängen an einem Job-Objekt, damit sie mit der App sterben.
- **Ereignisse:** Dienste lösen Ereignisse über `Cavea.Core.Gemeinsam.Ereignisse` aus; ein fehlerhafter Empfänger wird geloggt und hält die übrigen nicht auf.
- **Gemeinsame Bausteine statt eigener Kopien:** `TwitchLogin` (Prüfen und Normalisieren von Logins), `TwitchSeiten` (Kanalseite, Popout, Anmeldung, `IstTwitch`), `AtomareDatei` (jedes Schreiben von Dateien), `ChatRegeln` (Länge in Codepoints), `Profilbilder` (Adressen der Profilbilder von Kanälen).
- **Kanalbilder:** Die Seitenleiste zeigt je Kanal das Twitch-Profilbild, rund, ausgeklappt wie eingeklappt, mit rotem Live-Punkt (Ring in `Hintergrund.Fenster`). Die Adressen kommen aus `Core/Twitch/Profilbilder` (Helix `users`, Feld `profile_image_url`), den sich Seitenleiste und Yamtrack-Scrobbler teilen: nur mit Anmeldung, nur noch unbekannte Kanäle, höchstens 100 je Anfrage, Ergebnis für die Laufzeit gemerkt (auch „kein Treffer“), nach einem Fehler fünf Minuten Ruhe, Fehler nur im Log. Die Seitenleiste fordert angemeldet alle Kanäle der Kanalliste auf einmal an (beim Start eine Anfrage je 100 Kanäle, danach nur neu hinzugefügte), damit ein Kanal sein Bild schon hat, wenn er live geht. Die Bilder lädt der gemeinsame `BildCache` (Platten-Cache), gezeichnet werden sie von `Kanaele/Kanalbild`. Ohne Anmeldung gibt es keine Abfrage; dann stehen, wie solange ein Bild lädt oder fehlt, die Anfangsbuchstaben auf `Hintergrund.Gedrueckt`. Bilder, die vor einer Abmeldung schon geladen waren, bleiben bis zum Neustart sichtbar.
- **Wiederholungen:** zwei bewusst verschiedene Strategien.
  - Netzverbindungen zu Twitch (IRC, EventSub, Helix) und das Senden an Yamtrack warten exponentiell mit Jitter (`Core/Twitch/Backoff`), damit viele Clients nach einer Störung nicht gleichzeitig wiederkommen.
  - Der Neustart einer Stream-Wiedergabe nutzt feste Stufen 2/5/10/20/30 s (`Wiedergabe/WachsenderAbstand`). Die Oberfläche zeigt „Neuer Versuch in N Sekunden“, und ein lokaler Prozess braucht keinen Jitter.
- **Freigabe:** Singletons gehören dem DI-Container, der sie beim Beenden asynchron freigibt (auf einem Pool-Thread). Was an den UI-Thread gebunden ist (Schattenplayer-Verwaltung, Stream-Bereich mit seinen MpvHosts), gibt das Herunterfahren vorher ausdrücklich auf dem UI-Thread frei. Deshalb ist jedes `DisposeAsync` idempotent, und der zweite Aufruf rührt nichts mehr an, was an die Oberfläche gebunden ist.
- **`ConfigureAwait`:** `Cavea.Core` hat keinen UI-Bezug und nutzt durchgängig `ConfigureAwait(false)` (erzwungen per CA2007). In Wiedergabe und App bleibt alles im aufrufenden Kontext, was den UI-Thread braucht (WebView2, MpvHost, Schattenplayer, ViewModels). Code auf eigenen Hintergrund-Threads nutzt `ConfigureAwait(false)`: das Postfach der `StreamWiedergabe` und die Streamlink-Prozesse.
- **Updater:** Portierung des Updaters von Tessera. Ein Befehlsstrom (`UpdateDienst`) prüft nach Plan (60 s nach dem Start, dann im Intervall, nach Fehlern ab 2 min wachsend) die Releases von `axelcypher/cavea-twitch` per ETag, wählt nach Kanal (Releases/Vorabversionen, SemVer-Vorrang) und merkt sich den Stand in `update.json` (nur übernommen, wenn alle Adressen zu diesem Repository gehören). Installiert wird nur nach Rückfrage: MSI und `SHA256SUMS.txt` laden, Prüfsumme vergleichen, die Datei während msiexec gegen Schreiben sperren und erneut prüfen. Das GitHub-Token (`latinum/github/releases`) wird bei jeder Prüfung neu gelesen, nur an `api.github.com` geschickt und nie geloggt; die Umleitung zum Speicher-Host folgt `GitHubUpdateHttp` selbst, nur per https auf die erlaubten GitHub-Hosts und ohne Token. Ohne MSI-Installation (Ordner `Program Files\Cavea` und UpgradeCode registriert) öffnet der Knopf die Release-Seite. Nach dem MSI-Update startet der Neustart-Manager Cavea wieder (`RegisterApplicationRestart`).
- **Zugangsdaten (Windows-Tresor):** gemeinsame Regeln der Latinum-Apps (Scry, Tessera, Cavea, Castellan). Nur Castellan liest Vault; Cavea liest nur generische Einträge des Windows-Tresors, benannt nach `<mount>/<pfad>/<FELD>` (einzige Ausnahme `latinum/github/releases`). Die Standardpfade stehen allein in `Zugangstabelle`; je Zugang kann `Einstellungen` einen eigenen Verweis halten (`vault:<mount>/<pfad>#<FELD>` oder `credman:<name>`, null heißt Standard; ungültige Verweise und Verweise genau auf den Standard macht `EinstellungsRegeln` zu null). Ein `credman:`-Name nach der Namensregel (`apps/<pfad…>/<FELD>`, `VaultQuelle.AusRegelname`) gilt wie `vault:apps/<pfad>#<FELD>` (`VerweisArt.Vault` mit Quelle, also in der App-Liste, gleicher Hinweis bei fehlendem Eintrag); ein anderer Name unter `apps/` (andere Schreibweise, zu wenige Segmente oder der abgetippte Platzhalter `apps/<pfad>#<FELD>`) ist ungültig, `Zugangsverweis.Pruefen` nennt beide richtigen Schreibweisen; nur Namen außerhalb von `apps/` sind `VerweisArt.Credman`, von Hand gepflegt und nicht in der Liste. Leere Verweisfelder zeigen als Platzhalter die Vault-Quelle des Standards („Standard: apps/<pfad>#<FELD>“), den Tresor-Namen nur der Bereich „Zugangsdaten“. Eingeschaltetes Yamtrack verlangt keine Eingabe; fehlen die Einträge, nennt der Hinweis sie. Alle Texte zu fehlenden Einträgen kommen aus `Zugangstexte` (Einstellungen, Einrichtung, Updates). `EinstellungsDienst.LadenAsync` lässt die `ZugangsvorgabenQuelle` die Einträge einmal nach den gespeicherten Verweisen lesen (fehlt ein Standard-Eintrag, gilt der alte Name `cavea/…`); die Werte überlagern Client-ID und Yamtrack-Adresse, `YamtrackTokenMitVorgabe` das Token. Änderungen wirken nach einem Neustart; das Update-Token liest der Updater bei jeder Prüfung. Damit Castellan nicht wissen muss, was Cavea braucht, schreibt `AppListenDienst` die App-Liste `%LOCALAPPDATA%\Latinum\credentials\cavea.json` (Format 1: `format`, `app`, `displayName`, `credentials[]` mit `target`, `mount`, `path`, `field`, `purpose`; nach `target` sortiert, höchstens 64 KB und 128 Einträge): beim Start und nach jeder Änderung der Einstellungen, nur bei geändertem Inhalt, atomar, jeder Fehler (auch unerwartete) nur im Log. Inhalt laut `AppListe.FuerCavea`: Client-ID immer, Yamtrack-Adresse und -Token nur bei eingeschaltetem Yamtrack, jeweils Standard, `vault:`-Verweis oder `credman:`-Name nach der Namensregel, dazu immer das Update-Token. `AbgleichTests` geht über die Leser (`ZugangsvorgabenQuelle`, `Updater`) und prüft für jeden Eintrag der `Zugangstabelle` in jeder Form des Verweises und für das Update-Token, dass der angefragte Eintrag mit Namen und Quelle in der geschriebenen Liste steht; benannte Ausnahmen sind die alten Namen (nur Ersatz) und `credman:`-Namen außerhalb von `apps/`. Der Bereich *Einstellungen → Zugangsdaten* (`ZugangsdatenViewModel`) zeigt dieselbe Liste mit Zustand (`IAnmeldedaten.Vorhanden`, ohne den Wert zu kopieren) und schreibt von Hand nur Namen aus dieser Liste (`CredWriteW`, Benutzer `latinum`, UTF-16LE, Puffer danach geleert). Werte erscheinen nie in Oberfläche oder Log.
- **Startbefehl und Einzelinstanz:** `Cavea.exe --kanal <Name oder Adresse>` (`Start/Startbefehl`, Logins über `Core/Kanaele/KanalEingabe` geprüft, höchstens zehn, Unbekanntes nur ins Log). Die erste Instanz hält den Mutex (`Einzelinstanz`) und lauscht auf einer benannten Pipe `Cavea.Kanal.<SID>.<Sitzung>` (`KanalWeitergabe`, `PipeOptions.CurrentUserOnly` auf beiden Seiten, Zeilen `kanal <login>\n`, höchstens 1 KB und zehn Kanäle, Lesefrist 2 s). Der Empfänger nimmt nur vollständige Zeilen mit einem kleingeschriebenen, gültigen Login, auch wenn die Lesefrist abläuft; eine abgeschnittene Zeile öffnet keinen falschen Kanal. Der Empfänger steht fest, bevor gelauscht wird; scheitert das Anlegen der Pipe fünfmal, versucht er es alle 30 s weiter. Eine weitere Instanz mit Kanälen gibt den Vordergrund frei (`AllowSetForegroundWindow`), reicht sie über die Pipe weiter (insgesamt höchstens 5 s: bis zu 3 s zum Verbinden, dazu 2 s, bis die erste gelesen hat, auch wenn sie hängt), weckt die erste in jedem Fall (ihr Einrichtungs- oder Anmeldedialog kommt nach vorne) und beendet sich. Ohne Kanäle bleibt es beim Weckruf. Läuft die zweite Instanz mit Administratorrechten, besteht sie die Prüfung von `CurrentUserOnly` nicht; dann bleibt es beim Weckruf ohne Kanal. Beim Beenden gibt die App Pipe und Mutex vor allem anderen frei. `KanalAnfragen` sammelt eigene und weitergereichte Kanäle, bis der Startablauf durch ist (höchstens zehn, ohne Doppelte), danach holt die App ihr Fenster nach vorne und `KanalStarter` öffnet auf dem UI-Thread: Kanäle der Kanalliste direkt, andere über `IKanalAufloeser` (Helix), Fehler als Dialog „Kanal öffnen“.
- **Analyzer:** Über die Standardregeln hinaus sind CA1001, CA1513, CA1822, CA1826, CA1859, CA1861, CA2012 und CA2016 Fehler (`.editorconfig`). Bewusst nicht aktiv: CA1707, weil Testnamen Unterstriche nutzen, und CA1848, weil die Logging-Leistung bei diesem Aufkommen nicht relevant ist.

## Aussehen

Designsystem „Latinum Glas“, Einzelheiten in [design.md](design.md).

- **Ressourcen:** `Themen/Farben.xaml` (Farben, Pinsel, Schriften, Maße) und `Themen/Stile.xaml` (Stile aller
  Steuerelemente, Konverter); `App.xaml` bindet sie ein. Ansichten nutzen nur diese Schlüssel, keine Farbwerte.
  `Themen/Farbpalette.cs` hält deckende Entsprechungen für Code (Kontrast der Namensfarben, DWM-Fensterrand).
- **Symbole:** Liniensymbole als Pfaddaten in `Themen/Symbole.cs`, gezeichnet von `Themen/SymbolBild`. Knöpfe zeigen
  einen Inhalt aus `Symbole` über den Vorlagenwähler `Symbolwahl` als Symbol, sonst als Text.
- **Fenster:** `Gemeinsam/Fensterrahmen` (eigene Titelleiste per WindowChrome, Snap-Layout, Vollbild, Glas) für
  Haupt- und Nebenfenster; ob Glas möglich ist, entscheidet `Gemeinsam/Glas` ohne Fenster (testbar).
- **Airspace:** Das Video ist ein eigenes Fenster (`MpvHost`); WPF zeichnet nie darüber. Bedienelemente stehen unter
  dem Bild, Popups und Menüs sind eigene Fenster und dürfen darüber liegen.

## Ablage zur Laufzeit

| Was | Wo |
|---|---|
| Einstellungen, Kanalliste | `%APPDATA%\Cavea\` (JSON, atomar geschrieben) |
| App-Liste der Zugangsdaten | `%LOCALAPPDATA%\Latinum\credentials\cavea.json` (atomar, nur bei geändertem Inhalt) |
| Zugang (DPAPI) | `%APPDATA%\Cavea\zugang.bin` |
| Yamtrack-Token (DPAPI) | `%APPDATA%\Cavea\yamtrack.bin` |
| Yamtrack-Warteschlange | `%APPDATA%\Cavea\yamtrack-warteschlange.json` (atomar geschrieben) |
| WebView2-Profil | `%LOCALAPPDATA%\Cavea\WebView2\` |
| Logs | `%LOCALAPPDATA%\Cavea\logs\` (täglich, 14 Tage) |
| Bild-Cache (Emotes, Badges, Profilbilder) | `%LOCALAPPDATA%\Cavea\cache\` |
| Update-Stand | `%LOCALAPPDATA%\Cavea\update.json` (atomar geschrieben) |
| Geladene Installer, msiexec-Protokolle | `%LOCALAPPDATA%\Cavea\updates\` (nur der jüngste bleibt liegen) |
