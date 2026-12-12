# Branches, Testbuilds und Releases

Cavea folgt demselben Ablauf wie die übrigen Latinum-Apps: Entwicklung auf `dev`, Releases per Pull Request von
`dev` nach `main`. Testbuilds behalten die Version und zählen nur die Buildnummer hoch; ein Release hebt die Version.

## Branches

- **`main`:** Standard-Branch und Release-Kanal. Jeder Stand von `main` ist ein Release mit Tag `vX.Y.Z`. `main`
  bekommt Änderungen nur per PR von `dev` (Release-PR), zusammengeführt als **Merge-Commit** (nie Squash oder Rebase,
  sonst laufen die Geschichten auseinander).
- **`dev`:** Entwicklung. Alle Feature- und Fix-PRs (und Dependabot, falls eingerichtet: `target-branch: dev`) gehen
  nach `dev`.
- Keine direkten Pushes auf `main` oder `dev`. Gemergt wird nach Review mit Note und grüner CI (Automerge: der Thread
  merged selbst oder GitHubs Auto-Merge).

## Version und Buildnummer

Die Version `X.Y.Z` (SemVer, optional `-rc.N`) steht nur in `Directory.Build.props` (`<Version>`). `dev` trägt die
Version des letzten Releases bzw. der zuletzt ausgelieferten Testbuilds; Testbuilds ändern sie nicht.

Die **Buildnummer N** ist `git rev-list --count <commit>` (ganze Geschichte nötig, `fetch-depth: 0`):

| Build | `<commit>` | Version in Cavea | Dateiversion / MSI | Dateinamen |
|---|---|---|---|---|
| Testbuild (Push auf `dev`, Start von Hand) | `HEAD` | `X.Y.Z (build N)` | `X.Y.Z.N` | `Cavea-X.Y.Z.N-windows-x64.msi` / `.zip` |
| Lokaler Testbuild (`tools\Baue-Paket.ps1`) | wie oben: `HEAD`, auf einem Release-Merge-Commit `HEAD^2` | `X.Y.Z (build N)` | `X.Y.Z.N` | wie Testbuild |
| Release (Push auf `main`) | Release-Merge-Commit: `HEAD^2` (der `dev`-Commit), sonst `HEAD` | `X.Y.Z (build N)` | `X.Y.Z.N` | `Cavea-X.Y.Z-win-x64.msi` / `.zip` / `.zip.sig`, `SHA256SUMS.txt` |
| Lokaler Build (`dotnet build`/`run`) | – | `X.Y.Z` | `X.Y.Z.0` | – |

- Ein Release hat dieselbe Nummer wie der Testbuild desselben Codes; spätere Testbuilds haben größere Nummern.
- `HEAD^2` gilt nur für den Release-Merge-Commit: `HEAD` ist ein Merge-Commit, liegt auf `main`, aber nicht auf
  `dev`, und sein zweiter Elternteil liegt auf `dev`. Alles andere zählt bis `HEAD`, auch Merge-Commits von
  Feature-PRs auf `dev` und Feature-Branches. Die Regel steht einmal in `tools/ReleaseHilfen.ps1`
  (`Get-Buildbasis`, `Get-Buildnummer`) und gilt für Testbuild, lokalen Build und Release gleich.
- Wird der Release-PR versehentlich als Squash oder Rebase gemergt, warnt der Release-Lauf (`::warning::`) und zählt
  bis `HEAD`; die Nummer passt dann nicht zum Testbuild. Eine Branch-Regel (Ruleset) für `main`, die nur
  Merge-Commits erlaubt, verlangt bei privaten Repos GitHub Pro; ohne sie sind Squash und Rebase in den
  Repo-Einstellungen weiter möglich, und es schützen nur diese Warnung und die Regel, Release-PRs immer als
  Merge-Commit zu mergen.
- N muss in das vierte Feld einer Windows-Dateiversion passen (1 bis 65535). Bei einer Vorabversion fällt der
  Zusatz in Datei- und MSI-Version weg (`0.3.0-rc.1` → `0.3.0.N`).
- **Anzeige:** `X.Y.Z (build N)`, genau so (klein „build“), in *Einstellungen → Updates* („Installiert: …“), im
  Bestätigungsfenster des Updates und im Log beim Start. Quelle ist `src/Cavea.App/Updates/AppVersion.cs`: die
  SemVer-Version aus der InformationalVersion, die Buildnummer aus dem vierten Feld der `FileVersion`
  (`-p:FileVersion=X.Y.Z.N`). Ohne Nummer (Feld fehlt oder 0) nur `X.Y.Z`.
- **Updater:** vergleicht nur SemVer (`X.Y.Z[-rc.N]`), nie die Buildnummer. Ein Testbuild `X.Y.Z (build N)` bekommt
  das Release `X.Y.Z` nicht angeboten, das nächste Release schon. Testbuilds sind keine GitHub-Releases und kommen
  nie über den Updater; der Kanal „Vorabversionen“ bietet nur Release-Kandidaten (`-rc.N`) an.
- Windows Installer vergleicht nur die ersten drei Stellen; `AllowSameVersionUpgrades` (installer/Package.wxs) lässt
  einen Build derselben Version den installierten ersetzen, auch einen Testbuild durch das Release.

### Versionen bisher

| Version | Stand |
|---|---|
| 0.1.0 | Release `v0.1.0` (MSI noch `0.1.0.<Laufnummer>`) |
| 0.2.0 | Nur Testbuilds mit eigener Zählung (lokal `0.2.0.1` bis `0.2.0.5`), nie als Release vergeben |
| 0.3.0 | Release `v0.3.0` (Latinum Glas, Kanalbilder, App-Symbol; enthält die Funktionen der nie veröffentlichten 0.2.0) |
| 0.3.1 | Release `v0.3.1` (transparentes App-Symbol ohne dunkle Kachel) |
| nächste | Größer als 0.3.1 |

## Testbuilds

Jeder Push auf `dev` startet den Workflow **Testbuild** (`.github/workflows/testbuild.yml`, von Hand auch auf jedem
anderen Branch): `tools/Get-Libmpv.ps1`, dann `tools/Baue-Paket.ps1`, signiert mit dem Latinum-Zertifikat (siehe
[Signieren](#signieren); ohne die Secrets mit Warnung unsigniert). Das Ergebnis (MSI, Zip, `SHA256SUMS.txt`) kommt
als Workflow-Artefakt `Cavea-X.Y.Z.N-windows-x64` (14 Tage). Läuft der Job für `dev` auf helen
(`vars.CI_RUNNER == 'helen'`), kopiert er MSI, Zip und `Cavea-X.Y.Z.N-SHA256SUMS.txt` flach in den Buildordner
`vars.TESTBUILD_DIR` (Standard `F:\Repositories\Builds`); fehlt der Ordner, gibt es nur einen Hinweis. Läufe von Hand
auf anderen Branches liegen nur als Artefakt vor, weil sie dieselbe Nummer wie ein `dev`-Testbuild tragen können.
Gebaute Programme werden nie gestartet.

Lokal baut `.\tools\Baue-Paket.ps1` dieselben Dateien mit derselben Nummer (`git rev-list --count HEAD`; die frühere
Zählerdatei `artifacts\release\buildnummer.txt` wird nicht mehr gelesen). `-Ablage <Ordner>` (oder
`CAVEA_BUILD_ABLAGE`) kopiert zusätzlich dorthin.

## Release-Regel

### Wann ein Release fällig ist

Claude entscheidet nach dieser Regel, ohne den Auftraggeber zu fragen.

Voraussetzungen (alle):
- CI auf `dev` ist grün, und jede Änderung seit dem letzten Release hat ihr Review mit Note.
- Ein Testbuild des aktuellen `dev`-Stands liegt im Buildordner, und der Auftraggeber hat dazu keinen offenen
  Einwand.
- Auf `dev` liegt keine halbfertige Funktion (sonst warten oder abschaltbar machen).

Anlass (mindestens einer):
- Ein vom Auftraggeber gemeldeter Fehler ist behoben und im Testbuild bestätigt: Patch-Release sofort.
- Eine Sicherheitslücke ist behoben: Patch-Release sofort.
- Eine Funktion ist vollständig auf `dev` und im Testbuild bestätigt.
- Auf `dev` liegen seit mindestens 7 Tagen unveröffentlichte Änderungen (Sammel-Release).

„Bestätigt“ heißt: Der Auftraggeber hat den Testbuild ausdrücklich für gut befunden, oder 48 Stunden nach dem
Hinweis auf den Testbuild liegt kein Einwand vor.

### Welche Version

- Patch (`X.Y.Z+1`): Fehlerbehebungen, kleine Verbesserungen ohne neue Einstellungen, Abhängigkeits-Updates.
- Minor (`X.Y+1.0`): neue Funktionen, neue Einstellungen oder Konfigurationsschlüssel, geändertes Verhalten.
- Major: nur nach Entscheidung des Auftraggebers.
- Vorabversion `X.Y.Z-rc.N` vor einem riskanten Release (Updater, Installer, Datenmigration): erscheint nur im
  Update-Kanal „Vorabversionen“; das endgültige `X.Y.Z` folgt nach Bestätigung.
- Ein Release hebt die Version immer an. Eine Version, die es schon als Release gab oder die vor dem Versions-PR
  schon Testbuilds trugen, wird nie wieder als Release vergeben.

### Ablauf

1. PR `release/vX.Y.Z` → `dev`: Version in `Directory.Build.props` heben und in `CHANGELOG.md` den Abschnitt
   `## [Unreleased]` zu `## [X.Y.Z] - YYYY-MM-DD` machen (darüber ein neues, leeres `## [Unreleased]`). Review mit
   Note, CI grün, Merge.
2. PR `dev` → `main` „Release X.Y.Z“: CI inklusive Release-Prüfung grün, dann Merge als Merge-Commit.
3. Der Workflow Release baut auf dem Push nach `main`, setzt das Tag `vX.Y.Z` und veröffentlicht das GitHub-Release;
   das Auto-Update von Cavea findet es dort.

Zwischen Schritt 1 und 2 wird nichts anderes nach `dev` gemergt. Hotfixes gehen denselben Weg (Fix-PR → `dev` →
Release).

### Release-Text

Der Text des GitHub-Release (und damit, was das Update-Fenster von Cavea zeigt) ist immer der Abschnitt
`## [X.Y.Z]` aus [`CHANGELOG.md`](../CHANGELOG.md), wie bei allen Latinum-Apps: Englisch, nach
[Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/), unter der Version nur `### Added`, `### Changed`,
`### Deprecated`, `### Removed`, `### Fixed` und `### Security` (in dieser Reihenfolge, leere weglassen), davor
optional ein kurzer Einleitungssatz. Hinweise zu Download, Voraussetzungen und Signatur stehen im
[README](../README.md#download), nicht im Changelog. Fehlt der Abschnitt, scheitern Release-Prüfung und
Veröffentlichung, bevor etwas veröffentlicht wird. Eigene Notizdateien je Version (früher `docs/releases/`) und von
GitHub erzeugte PR-Listen gibt es nicht mehr.

## Workflows

Alle Jobs laufen auf helen (`[self-hosted, windows, helen]`), solange die Repo-Variable `CI_RUNNER` `helen` ist,
sonst auf `windows-latest`.

- **Bauen und testen** (`build.yml`): Push auf `main` und `dev`, jeder Pull Request, von Hand. Tests der
  Release-Logik (`tools/tests/ReleaseHilfen.Tests.ps1` und `tools/tests/Signiere-Dateien.Tests.ps1`, in PowerShell 7
  und Windows PowerShell 5.1), Bauen, Tests,
  Prototyp. Für Pull Requests nach `main` zusätzlich der Job **release-pruefung** (`tools/Pruefe-Release.ps1 -Quelle
  <head>`): Quelle ist `dev`; Version gültig (einzige Versionsstelle `Directory.Build.props`); größer als das größte
  Tag `v*` (SemVer-Vorrang inklusive Vorabversion) und nicht gesperrt; Tag `vX.Y.Z` fehlt;
  `CHANGELOG.md` hat einen Abschnitt `## [X.Y.Z]` mit Inhalt. Für andere Pull Requests wird der Job übersprungen.
- **Testbuild** (`testbuild.yml`): siehe oben.
- **Release** (`release.yml`):
  - *Push auf `main`:* Version lesen; gibt es das Tag schon, endet der Lauf mit einem Hinweis. Sonst
    `tools/Pruefe-Release.ps1`, testen, Zip und MSI aus demselben Publish-Ordner bauen (Buildnummer wie oben), die
    eigenen Programme vor Zip und MSI und danach das MSI mit dem Latinum-Zertifikat signieren (ohne die Secrets
    bricht der Lauf ab, siehe [Signieren](#signieren)), `SHA256SUMS.txt` schreiben, das Zip mit dem Tauri-Schlüssel
    signieren (Secrets `TAURI_SIGNING_PRIVATE_KEY`,
    `TAURI_SIGNING_PRIVATE_KEY_PASSWORD`), dann veröffentlicht der gemeinsame Baustein
    `axelcypher/ci-workflows/.github/actions/github-release@v1` (bash, auch auf Windows): Tag und Release entstehen
    zusammen auf dem gepushten Commit (Titel = Tag, Vorabversion bei Suffix). Ein mit `GITHUB_TOKEN` angelegtes Tag
    startet keine weiteren Workflows, deshalb baut dieser Lauf selbst.
  - *Tag `v*` von Hand gepusht oder Start von Hand mit Tag:* baut genau dieses Tag (die Version in
    `Directory.Build.props` muss passen, das Tag muss auf `main` liegen) und legt das Release an oder ergänzt
    fehlende Dateien; vorhandene Dateien eines veröffentlichten Release ersetzt der Baustein nie (zum Ersetzen erst
    das Asset auf GitHub löschen). Den Start von Hand mit Tag vom Branch `main` aus wählen: Die Signier-Secrets gibt es nur auf `main` und Versions-Tags, sonst bricht der
    Lauf ab.
  - *Start von Hand mit „Probelauf“:* baut den gewählten Branch und lädt Zip, MSI und Prüfsummen als Artefakt hoch,
    ohne etwas zu veröffentlichen und ohne zu signieren (weder Authenticode noch Tauri). Probeläufe haben eine
    eigene Concurrency-Gruppe und verdrängen keinen wartenden Release-Lauf.
  - Rechte: Nur der Job, der Tag und Release anlegt, hat `contents: write`; der Plan-Job liest nur.
  - Asset-Namen (`Cavea-X.Y.Z-win-x64.msi`, `.zip`, `.zip.sig`, `SHA256SUMS.txt`) erwartet der Updater
    (`src/Cavea.Core/Updates/UpdateQuelle.cs`); sie ändern sich nicht.

## Signieren

Testbuilds und Releases tragen eine Authenticode-Signatur mit dem selbst ausgestellten **Latinum**-Zertifikat
(`CN=Latinum`, Fingerabdruck `ACBC5CA496DA5A78048D7257EFC973874D5233E3`, gültig bis 2036-11-29), das alle Latinum-Apps
(Tessera, Castellan, Cavea, Scry, Fenestra) gemeinsam nutzen. Angelegt wurde es am 2026-12-02 auf dem PC des
Auftraggebers; der private Schlüssel liegt nur dort, in dessen Sicherung und in den Repository-Secrets
`LATINUM_SIGN_PFX_BASE64` (PFX, Base64) und `LATINUM_SIGN_PASSWORD` (sein Passwort), die jedes Latinum-Repository
unter diesen Namen hat. Wie Nutzer die Signatur prüfen und dem Zertifikat optional vertrauen:
[README](../README.md#signatur).

- `tools/Signiere-Dateien.ps1 -Dateien <Dateien> [-Pflicht]` signiert mit `signtool` aus dem neuesten Windows SDK
  (SHA-256, Zeitstempel nach RFC 3161, Standard `http://timestamp.digicert.com`, anders mit
  `LATINUM_SIGN_TIMESTAMP`). Scheitert `signtool` (meist antwortet der Zeitstempeldienst nicht), folgen zwei weitere
  Versuche, dann scheitert der Build. Der Windows-Runner (helen oder `windows-latest`) braucht dafür das Windows SDK
  mit `signtool.exe`; fehlt es, scheitert auch ein Testbuild mit Secrets.
- Signiert werden die eigenen Programme im Publish-Ordner (`Cavea.exe`, `Cavea*.dll`, `Get-CaveaEigeneDateien` in
  `tools/ReleaseHilfen.ps1`), bevor sie ins Zip und ins MSI kommen, danach das MSI; die Prüfsummen und die
  Tauri-Signatur entstehen erst danach. Fremde Dateien (.NET-Runtime, libmpv, WebView2) bleiben, wie sie sind.
- Angenommen wird nur das Latinum-Zertifikat: Sein öffentlicher Teil liegt in `docs/latinum-codesign.cer`, ein
  anderes PFX bricht vor dem Signieren ab; dass README und diese Seite seinen Fingerabdruck nennen, prüft
  `tools/tests/Signiere-Dateien.Tests.ps1`. Windows vertraut dem selbst ausgestellten Zertifikat auf dem Runner
  nicht, `signtool verify /pa` scheiterte; das Skript prüft jede Datei deshalb mit `Get-AuthenticodeSignature`
  (`Get-CaveaSignaturProblem`: genau dieses Zertifikat, Status `Valid` oder `UnknownError` für eine nicht
  vertrauenswürdige Wurzel, mit Zeitstempel; `NotTrusted` heißt ausdrücklich gesperrt und scheitert).
- Ohne die beiden Werte warnt das Skript und signiert nichts (lokaler Bau, Testbuild); ein Release (`-Pflicht`) bricht
  ab. Der Probelauf signiert nie, ein Testbuild nur auf `dev` (von Hand auf einem anderen Branch bleibt er
  unsigniert).
- Die Workflows geben die Signier-Secrets (Latinum und Tauri) nur dort weiter, wo signiert wird: `testbuild.yml` nur
  auf `dev`, `release.yml` nur auf `main` und Versions-Tags `v*`, und ein Tag baut nur, wenn es auf `main` liegt (Job
  `plan`). Eine GitHub-Umgebung mit Branch-Regel, die das auf
  dem Server erzwingen würde, gibt es für private Repos nur in bezahlten Tarifen; die Sperre im Workflow schützt vor
  einem versehentlichen Lauf, nicht vor einem absichtlich geänderten Workflow. `tools/tests/Signiere-Dateien.Tests.ps1`
  prüft, dass sie bleibt.
- Das PFX liegt nur für den Aufruf im temporären Ordner (`RUNNER_TEMP`) und wird danach gelöscht. Das Passwort wird nie
  ausgegeben; `signtool` bekommt es auf der Befehlszeile (`/p`), wo andere Prozesse desselben PCs es für die Dauer des
  Aufrufs sehen könnten.
- Ein neues Zertifikat braucht neue Secrets in allen Latinum-Repos, die neue `docs/latinum-codesign.cer` und den
  neuen Fingerabdruck hier, im README und in der Doku der anderen Apps.
