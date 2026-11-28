# Arbeitsregeln für dieses Repository

Cavea ist ein Twitch-Client für Windows (C#/.NET 10, WPF, WiX-MSI). Überblick: [README.md](README.md), Aufbau:
[docs/architektur.md](docs/architektur.md), Fachbegriffe: [CONTEXT.md](CONTEXT.md). Code-Kommentare und Doku auf
Deutsch.

## Branches und Releases

- `main` ist der Release-Kanal, entwickelt wird auf `dev`. Feature- und Fix-PRs gehen nach `dev`, Releases per PR
  von `dev` nach `main` (Merge-Commit). Keine direkten Pushes auf `main` oder `dev`.
- Jeder Push auf `dev` baut einen Testbuild „X.Y.Z (build N)“; ein Release hebt die Version in
  `Directory.Build.props` und braucht `docs/releases/vX.Y.Z.md`.
- Wann ein Release fällig ist, welche Version es bekommt und wie die Workflows arbeiten, steht verbindlich in
  [docs/releasing.md](docs/releasing.md).

## Review

Jede Codeänderung bekommt vor dem Merge ein Review mit Note (1–6) im PR. Reine Tippfehler in der Doku sind
ausgenommen.

## Regeln

- Keine Modellnamen in Code, Doku oder Commit-Nachrichten.
- Prüfungen vor jedem Commit: `dotnet build Cavea.slnx -c Release` (Warnungen sind Fehler) und
  `dotnet test --solution Cavea.slnx -c Release`.
