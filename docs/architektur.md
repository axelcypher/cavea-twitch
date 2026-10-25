# Architektur

Grundlage sind [CONTEXT.md](../CONTEXT.md) (Fachbegriffe) und die ADRs in [docs/adr](adr).

## Projekte

| Projekt | Ziel | Inhalt |
|---|---|---|
| `src/Cavea.Core` | `net10.0` | Fachlogik und Twitch-Anbindung ohne WPF/Windows: Kanalliste, Tracking-Planung, Einstellungen, Device-Code-Anmeldung, Helix, IRC-Chat, EventSub-Flüstern, Emote-Anbieter (7TV, BTTV, FFZ), Nachrichtenzerlegung |
| `src/Cavea.Wiedergabe` | `net10.0-windows` | Eingebetteter mpv (libmpv, `MpvHost` als HwndHost), Streamlink-Unterprozesse, Schattenplayer und gemeinsames WebView2-Profil |
| `src/Cavea.App` | `net10.0-windows`, WinExe | WPF-Oberfläche (MVVM mit CommunityToolkit.Mvvm), Kompositionswurzel (Generic Host), DPAPI-Zugangsspeicher, Logging (Serilog) |
| `tests/*` | | xUnit v3 je Projekt; `dotnet test --solution Cavea.slnx` (Microsoft.Testing.Platform laut `global.json`) |

Abhängigkeiten nur in Pfeilrichtung: `App → Wiedergabe → Core`, `App → Core`.

## Verträge

Die öffentlichen Schnittstellen stehen in eigenen Dateien und ändern sich nur bewusst:

- `Cavea.Core/Kanaele/*`: `Kanal`, `LiveStatus`, `IKanalliste`, `ILiveStatusDienst`, `IKanalAufloeser`
- `Cavea.Core/Tracking/Tracking.cs`: `TrackingLage`, `TrackingZuteilung`, `ITrackingPlaner`
- `Cavea.Core/Einstellungen/Einstellungen.cs`: `Einstellungen`, `IEinstellungen`
- `Cavea.Core/Twitch/*`: `ITwitchAnmeldung`, `IZugangsSpeicher`, `IHelixClient`, Fehlertypen
- `Cavea.Core/Chat/*`: Chat-Ereignisse, Fragmente, `IChatDienst`, `IFluesterDienst`
- `Cavea.Core/Emotes/Emote.cs`: `Emote`, `IEmoteAnbieter`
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

## Ablage zur Laufzeit

| Was | Wo |
|---|---|
| Einstellungen, Kanalliste | `%APPDATA%\Cavea\` (JSON, atomar geschrieben) |
| Zugang (DPAPI) | `%APPDATA%\Cavea\zugang.bin` |
| WebView2-Profil | `%LOCALAPPDATA%\Cavea\WebView2\` |
| Logs | `%LOCALAPPDATA%\Cavea\logs\` (täglich, 14 Tage) |
| Bild-Cache (Emotes, Badges) | `%LOCALAPPDATA%\Cavea\cache\` |
