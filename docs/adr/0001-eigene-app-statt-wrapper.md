# Eigene App mit eingebettetem mpv statt Wrapper um mpv und Chatterino

Das bisherige Setup aus getrennten mpv- und Chatterino-Fenstern ist fehleranfällig: Stream und Chat müssen separat verschoben werden und passen nicht zuverlässig zusammen. Wir bauen deshalb eine eigene Windows-App (C#/.NET, WPF), die mpv als Bibliothek (libmpv) einbettet und den Chat selbst zeichnet, sodass Stream und Chat in einem Fenster leben.

## Verworfene Optionen

- **Wrapper, der mpv und Chatterino fernsteuert**: Ein gemeinsames Fenster wäre nur über Fenster-Tricks möglich, weil sich Chatterino (Qt) nicht sauber in ein fremdes Fenster einbetten lässt. Genau diese Kopplung zweier Fenster ist das Problem, das gelöst werden soll.
- **Tauri (Rust)**: mpv über einer Web-Oberfläche einzubetten ist umständlich.
- **C++/Qt wie Chatterino**: Qt bringt ein eigenes Chromium mit, das sich mit dem WebView2-basierten Schattenplayer (ADR 0002) schlecht verträgt.

## Folgen

Der Chat inklusive Emotes (Twitch, 7TV, BTTV, FFZ), Badges, Antworten, Hervorhebungen, Nutzerkarten und Whispers muss nachgebaut werden; das ist der größte Einzelbrocken des Projekts. Moderationswerkzeuge sind bewusst ausgeklammert.
