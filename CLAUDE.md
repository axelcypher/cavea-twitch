# Arbeitsregeln für dieses Repository

Cavea ist ein Twitch-Client für Windows (C#/.NET 10, WPF, WiX-MSI). Überblick: [README.md](README.md), Aufbau:
[docs/architektur.md](docs/architektur.md), Fachbegriffe: [CONTEXT.md](CONTEXT.md). Code-Kommentare und Doku auf
Deutsch.

## Branches und Releases

- `main` ist der Release-Kanal, entwickelt wird auf `dev`. Feature- und Fix-PRs gehen nach `dev`, Releases per PR
  von `dev` nach `main` (Merge-Commit). Keine direkten Pushes auf `main` oder `dev`.
- Jeder Push auf `dev` baut einen Testbuild „X.Y.Z (build N)“; ein Release hebt die Version in
  `Directory.Build.props` und braucht den Abschnitt `## [X.Y.Z]` in `CHANGELOG.md` (Englisch, Keep a Changelog); er
  ist der Text des GitHub-Release.
- Wann ein Release fällig ist, welche Version es bekommt und wie die Workflows arbeiten, steht verbindlich in
  [docs/releasing.md](docs/releasing.md).

## Review

Jede Codeänderung bekommt vor dem Merge ein Review mit Note (1–6) im PR. Reine Tippfehler in der Doku sind
ausgenommen.

## Regeln

- Keine Modellnamen in Code, Doku oder Commit-Nachrichten.
- Prüfungen vor jedem Commit: `dotnet build Cavea.slnx -c Release` (Warnungen sind Fehler) und
  `dotnet test --solution Cavea.slnx -c Release`.

## CI: lokal prüfen, einmal pushen, nur grün mergen (verbindlich seit 11.12.2026)

Agenten pushen mit dem Konto des Auftraggebers; jeder rote **oder abgebrochene** CI-Lauf geht
als Mail an ihn. Branch-Schutz mit Pflicht-Checks gibt es nicht, die Regel hängt an jedem
Agenten.

- **Vor jedem Push lokal prüfen**, mit den Prüfungen oben. Was im Container nicht läuft (etwa
  Windows-Teile), vor dem Push nennen und im CI-Lauf abwarten.
- **Commits sammeln und einmal pushen.** Ein weiterer Push kann den laufenden Lauf abbrechen
  (`cancel-in-progress`), auch das gibt eine Mail.
- **Nie Commit und Merge direkt nacheinander.** Gemergt wird erst, wenn alle Checks des letzten
  Commits grün sind.
- Werkzeugversionen in der CI pinnen (Actions, Toolchains, SDKs).

## helen (PC des Auftraggebers)

- Repositories liegen auf helen **nur unter `F:\Repositories\GitHub\<repo>`**. Direkt unter
  `F:\Repositories` sind Repositories verboten, auch temporäre Klone, Test-Klone und Worktrees.
  Vor jedem `git clone`, `gh repo clone` oder `git worktree add` den Zielpfad ausschreiben, auch
  in Anweisungen an andere Sitzungen; Pfade nie raten.
- helen hat kein Wake-on-LAN. Eingeschaltet wird sie über Home Assistant (Homelab-Doku im
  Obsidian-Vault), danach meldet sich der Auftraggeber selbst an.
- Bei Fragen zum Homelab zuerst die Doku im Vault (`homelab-docs/`) lesen, Logs zuerst über den
  zentralen Logserver, erst danach auf den Systemen selbst nachsehen.
