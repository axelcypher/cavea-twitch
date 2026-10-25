# Streamlink als Stream-Quelle für den eingebetteten mpv

libmpv spielt keine Twitch-Kanäle direkt ab; jemand muss die HLS-Adresse samt Zugriffstoken besorgen und Werbeblöcke behandeln. Wir starten dafür je Stream einen Streamlink-Unterprozess mit lokaler HTTP-Ausgabe (`--player-external-http` auf 127.0.0.1) und lassen libmpv diese Adresse abspielen. Das entspricht dem bisherigen Setup aus mpv und Chatterino, nur ohne eigenes Player-Fenster.

## Verworfene Optionen

- **Eigene Auflösung über Twitchs interne Playback-Schnittstelle** (GraphQL-Token plus Usher-Playlist, wie Streamlink intern): keine externe Abhängigkeit, aber kein Werbefilter, inoffizielle Schnittstelle, und jede Twitch-Änderung müssten wir selbst nachziehen. Streamlink wird dafür von einer großen Gemeinschaft gepflegt.
- **mpv mit ytdl-Hook (yt-dlp)**: ebenfalls eine externe Abhängigkeit, ohne Werbefilter und mit schwächerer Low-Latency-Unterstützung für Twitch.

## Folgen

- Streamlink muss installiert sein; der Pfad ist einstellbar, die App prüft beim Start und erklärt, was fehlt.
- Jeder Stream kostet einen zusätzlichen Prozess. Die Prozesse hängen an einem Job-Objekt, damit sie mit der App enden.
- Qualitätswechsel startet Streamlink neu; die verfügbaren Qualitäten liefert `streamlink --json`.
- libmpv selbst kommt aus dem mpv-dev-Paket von shinchiro/mpv-winbuild-cmake (`tools/Get-Libmpv.ps1`, Prüfsumme aus der Release-API).
