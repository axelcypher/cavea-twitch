# <img src="src/Cavea.App/Themen/Cavea.png" width="32" height="32" alt="" /> Cavea

Windows-App zum Schauen von Twitch-Streams: eingebetteter mpv und eigener Chat in einem Fenster, mit Multiview und andockbarem Chat. Unsichtbare Schattenplayer sorgen dafür, dass Twitch Watchtime, Watch Streaks und Kanalpunkte weiter erfasst. Ersetzt das Gespann aus mpv und Chatterino.

Fachbegriffe: [CONTEXT.md](CONTEXT.md) · Entscheidungen: [docs/adr](docs/adr) · Aufbau: [docs/architektur.md](docs/architektur.md) · Änderungen je Version: [CHANGELOG.md](CHANGELOG.md)

## Download

Unter [Releases](../../releases) liegen je Version der Installer `Cavea-<version>-win-x64.msi` (installiert nach `Program Files\Cavea`, mit Startmenü-Eintrag; nur so kann Cavea sich selbst aktualisieren, siehe [Updates](#updates)) und dasselbe als eigenständiges Paket `Cavea-<version>-win-x64.zip` (mit .NET-Runtime und libmpv): entpacken, `Cavea.exe` starten. `SHA256SUMS.txt` enthält die Prüfsummen beider Dateien. Streamlink, WebView2 und eine eigene Twitch-Anwendung (siehe unten) brauchst du trotzdem. Die `.sig` daneben ist eine Signatur im Format des Tauri-Updaters; der öffentliche Schlüssel liegt in [docs/cavea-signatur.pub](docs/cavea-signatur.pub).

### Signatur

`Cavea.exe`, Caveas eigene Assemblies (`Cavea*.dll`) und das MSI sind mit Authenticode signiert, mit dem **selbst ausgestellten** Code-Signing-Zertifikat **Latinum** (`CN=Latinum`), das alle Latinum-Apps (Tessera, Castellan, Cavea, Scry, Fenestra) gemeinsam nutzen, und mit Zeitstempel; Testbuilds ebenso. Releases bis 0.1.0 sind unsigniert. Die Dateien der .NET-Runtime tragen Microsofts Signatur, libmpv bleibt unsigniert. Windows kennt das Zertifikat nicht: SmartScreen warnt beim heruntergeladenen MSI („Weitere Informationen“, dann „Trotzdem ausführen“), und die Benutzerkontensteuerung nennt einen unbekannten Herausgeber, solange du dem Zertifikat nicht vertraust. Die Signatur zeigt trotzdem, dass die Datei seit dem Signieren unverändert ist und von diesem Zertifikat stammt:

```powershell
$signatur = Get-AuthenticodeSignature .\Cavea-<version>-win-x64.msi
$signatur.SignerCertificate.Thumbprint
$signatur.Status
```

Der Fingerabdruck muss `ACBC5CA496DA5A78048D7257EFC973874D5233E3` sein. Der Status lautet `UnknownError`, solange Windows dem Zertifikat nicht vertraut, danach `Valid`. `NotTrusted` heißt: Das Zertifikat ist auf diesem PC gesperrt (Speicher *Nicht vertrauenswürdige Zertifikate*); `HashMismatch` oder `NotSigned` heißen: beschädigt oder nicht die signierte Datei.

**Optional dem Zertifikat vertrauen** (nur wenn du der Quelle traust; Windows vertraut danach **allem**, was mit diesem Zertifikat signiert ist, also allen Latinum-Apps, und nennt *Latinum* als Herausgeber). In einer PowerShell mit Administratorrechten, im Download-Ordner:

```powershell
$signatur = Get-AuthenticodeSignature .\Cavea-<version>-win-x64.msi
if ($signatur.SignerCertificate.Thumbprint -ne 'ACBC5CA496DA5A78048D7257EFC973874D5233E3') { throw 'Falsches Zertifikat.' }
Export-Certificate -Cert $signatur.SignerCertificate -FilePath latinum-codesign.cer
Import-Certificate -FilePath latinum-codesign.cer -CertStoreLocation Cert:\LocalMachine\Root
Import-Certificate -FilePath latinum-codesign.cer -CertStoreLocation Cert:\LocalMachine\TrustedPublisher
```

Das Zertifikat liegt dann unter „Vertrauenswürdige Stammzertifizierungsstellen“ (ein selbst ausgestelltes Zertifikat ist seine eigene Stammzertifizierungsstelle) und „Vertrauenswürdige Herausgeber“. Wer ihm schon für eine andere Latinum-App vertraut, muss nichts tun. Rückgängig: in `certlm.msc` aus beiden Ordnern löschen. Dasselbe öffentliche Zertifikat liegt im Repository als [docs/latinum-codesign.cer](docs/latinum-codesign.cer). Der Updater prüft das MSI gegen `SHA256SUMS.txt`, nicht seine Signatur.

Releases baut `.github/workflows/release.yml` beim Merge des Release-PRs von `dev` nach `main` (oder bei einem Tag `v*`, oder von Hand): testen, Paket und MSI aus demselben Publish-Ordner bauen und mit dem Latinum-Zertifikat signieren (Secrets `LATINUM_SIGN_PFX_BASE64` und `LATINUM_SIGN_PASSWORD`), `SHA256SUMS.txt` schreiben, das Zip mit den Secrets `TAURI_SIGNING_PRIVATE_KEY` und `TAURI_SIGNING_PRIVATE_KEY_PASSWORD` signieren, Tag und Release anlegen (über den gemeinsamen Baustein `github-release` aus `axelcypher/ci-workflows`; der Release-Text ist der Abschnitt der Version aus [CHANGELOG.md](CHANGELOG.md)). Die Windows-Version des MSI ist `X.Y.Z.<build>` (ohne Vorab-Suffix). Branches, Testbuilds, Buildnummer und die Regel, wann ein Release fällig ist: [docs/releasing.md](docs/releasing.md).

## Voraussetzungen

- Windows 10 oder 11 (x64) mit WebView2-Runtime (bei Windows 11 vorinstalliert)
- [Streamlink](https://streamlink.github.io/) 8.x (geprüft mit 8.6.2), im `PATH` oder mit eingestelltem Pfad
- libmpv: `tools\Get-Libmpv.ps1` lädt `libmpv-2.dll` aus dem mpv-dev-Paket von shinchiro/mpv-winbuild-cmake nach `lib\` und prüft die SHA-256-Prüfsumme
- Zum Bauen: .NET 10 SDK

## Twitch-Anwendung registrieren

Cavea meldet sich mit einer eigenen Twitch-Anwendung an (Device-Code-Flow, kein Client-Secret nötig):

1. Auf [dev.twitch.tv/console](https://dev.twitch.tv/console) eine Anwendung registrieren.
2. Client-Typ **Öffentlich**, OAuth-Redirect-URL `http://localhost`.
3. Die Client-ID beim ersten Start von Cavea eintragen. Sie steht danach in den Einstellungen.

## Zugangsdaten aus dem Windows-Tresor

Wie die anderen Latinum-Apps (Scry, Tessera, Castellan) liest Cavea Client-ID, Yamtrack-Adresse und Yamtrack-Token auf Wunsch aus der Windows-Anmeldeinformationsverwaltung („Windows-Tresor“), aus generischen Einträgen des angemeldeten Nutzers (der Wert steht im Kennwort). Den Vault-Zugang trägt man einmal in Castellan ein; Castellan füllt die Einträge dann aus Vault. Cavea selbst liest nie Vault.

Die Namen folgen der gemeinsamen Regel `<mount>/<pfad>/<FELD>`, die Standardpfade stehen an einer Stelle im Code (`src/Cavea.Core/Anmeldedaten/Zugangstabelle.cs`):

| Eintrag im Windows-Tresor | Quelle in Vault | Inhalt | alter Name (Ersatz) |
|---|---|---|---|
| `apps/windows/cavea/oauth/CLIENT_ID` | `apps/windows/cavea/oauth#CLIENT_ID` | Client-ID der eigenen Twitch-Anwendung | `cavea/twitch/clientid` |
| `apps/server/yamtrack/api-cavea/URL` | `apps/server/yamtrack/api-cavea#URL` | Adresse der Yamtrack-Instanz, etwa `https://yamtrack.example.org` | `cavea/yamtrack-plus/url` |
| `apps/server/yamtrack/api-cavea/TOKEN` | `apps/server/yamtrack/api-cavea#TOKEN` | API-Token für Yamtrack | `cavea/yamtrack-plus/apitoken` |
| `latinum/github/releases` | `apps/extern/github/latinum-releases-read#TOKEN` | Token für die Updates (siehe [Updates](#updates)) | |

Fehlt ein Standard-Eintrag, liest Cavea ersatzweise den alten Namen. Je Zugang lässt sich unter *Einstellungen* ein eigener Eintrag festlegen (Feld „Eintrag im Windows-Tresor …“, leer heißt Standard; der Platzhalter nennt die Vault-Quelle des Standards, etwa „Standard: apps/windows/cavea/oauth#CLIENT_ID“):

- `vault:<mount>/<pfad>#<FELD>`: ein anderer Vault-Pfad; gelesen wird der Eintrag `<mount>/<pfad>/<FELD>`, den Castellan aus genau diesem Pfad füllt. Nennt er genau den Standardpfad, gilt er als Standard.
- `credman:apps/<pfad>/<FELD>`: ein Name nach der Namensregel (erstes Segment genau `apps`, mindestens drei Segmente, Pfad und Feld wie bei `vault:`) gilt wie `vault:apps/<pfad>#<FELD>`: Castellan füllt ihn, er steht in der App-Liste. Ist es genau der Standard-Eintrag, gilt das Feld als Standard (samt altem Namen als Ersatz). Jeder andere Name unter `apps/` (etwa der abgetippte Platzhalter `apps/<pfad>#<FELD>` oder `Apps/…`) ist ungültig; die Meldung nennt beide richtigen Schreibweisen.
- `credman:<Name>`: jeder andere, von Hand gepflegte Eintrag; Castellan kümmert sich nicht darum.

Was im Tresor steht, hat Vorrang: Die Felder in den Einstellungen sind dann gesperrt und zeigen, woher der Wert kommt; die Einrichtung beim ersten Start entfällt mit der Client-ID. Gespeichert wird nichts davon in Cavea. Cavea liest die Einträge beim Start, Änderungen (auch an den eigenen Einträgen) wirken nach einem Neustart. Yamtrack schaltet man weiterhin unter *Einstellungen → Yamtrack* ein; Adresse und Token dürfen dabei leer bleiben, dann kommen sie aus dem Tresor, und ein Hinweis nennt die Einträge, die noch fehlen. Ebenso nennen die Einrichtung beim ersten Start und die Statuskarte der Updates den fehlenden Eintrag.

**App-Liste für Castellan:** Welche Einträge Cavea gerade liest, schreibt es nach `%LOCALAPPDATA%\Latinum\credentials\cavea.json` (beim Start und nach jeder Änderung der Einstellungen, nur bei geändertem Inhalt): die Client-ID, Yamtrack-Adresse und -Token nur bei eingeschaltetem Yamtrack, und das Update-Token; von Hand gepflegte `credman:`-Einträge außerhalb der Namensregel nicht. Ein Test (`AbgleichTests`) prüft für jeden Zugang in jeder Form des Verweises und für das Update-Token, dass der Eintrag, den Cavea liest, mit demselben Namen und derselben Vault-Quelle in der Liste steht. Castellan liest alle Listen in diesem Ordner und legt die Einträge an, wenn dort der automatische Abgleich eingeschaltet ist. Werte stehen nie darin.

**Ohne Castellan** zeigt *Einstellungen → Zugangsdaten* jeden Eintrag der Liste mit Zustand „Vorhanden“ oder „Fehlt“; „Wert speichern …“ legt ihn von Hand an (maskierte Eingabe, Benutzer `latinum`, nur Namen aus Caveas Liste), „Neu prüfen“ liest die Zustände neu. Ebenso geht es mit `cmdkey`, das das Kennwort abfragt:

```powershell
cmdkey /generic:apps/windows/cavea/oauth/CLIENT_ID /user:latinum /pass
```

## Updates

Cavea sucht selbst nach neuen Versionen (unter *Einstellungen → Updates*): **Aus**, **Releases** (Standard) oder **Vorabversionen** (auch `-rc`, `-beta` …; Testbuilds kommen nie über den Updater), dazu das Prüfintervall in Stunden (1–720, Standard 6). Die erste Prüfung kommt eine Minute nach dem Start, nach einem Fehler früher (ab 2 Minuten, wachsend bis zum Intervall). „Jetzt prüfen“ prüft sofort.

Ist eine neuere Version da, erscheint im Hauptfenster einmal je Version eine Leiste und danach ein Eintrag in der Statusleiste. „Installieren …“ zeigt die Release-Notizen; nach der Bestätigung lädt Cavea das MSI nach `%LOCALAPPDATA%\Cavea\updates\`, prüft es gegen `SHA256SUMS.txt` aus demselben Release und startet `msiexec /i … /passive /norestart` (Protokoll `install-<version>.log` daneben). Der Installer schließt Cavea und startet es danach wieder. Läuft Cavea nicht aus der MSI-Installation (etwa aus dem Zip), öffnet derselbe Knopf die Release-Seite. Läuft Cavea als Administrator, installiert es nicht selbst.

Das Repository ist privat. Den Zugang liest Cavea bei jeder Prüfung aus der Windows-Anmeldeinformationsverwaltung, aus dem generischen Eintrag `latinum/github/releases` (das Token steht im Kennwort; ein Fine-grained Token mit „Contents: Read“ auf `axelcypher/cavea-twitch` genügt):

```powershell
cmdkey /generic:latinum/github/releases /user:latinum /pass
```

Das Token geht nur an `api.github.com`; die Dateien kommen über die Asset-Adressen der API, die Weiterleitung zum Speicher von GitHub folgt Cavea selbst und ohne Token. Fehlt es, meldet die Statuskarte „Das Repository ist privat: Token in der Anmeldeinformationsverwaltung unter `latinum/github/releases` hinterlegen“; ein ungültiges Token heißt „Token ungültig oder abgelaufen“.

## Bauen, testen, starten

```powershell
.\tools\Get-Libmpv.ps1
dotnet build Cavea.slnx -c Release
dotnet test --solution Cavea.slnx
dotnet run --project src\Cavea.App -c Release
```

Installer und Paket baut `tools\Baue-Paket.ps1`: `artifacts\release\Cavea-<version>.<build>-windows-x64.msi` (WiX, installiert nach `Program Files\Cavea` mit Startmenü-Eintrag), dasselbe als `.zip` zum Entpacken und `SHA256SUMS.txt`. Die Buildnummer ist `git rev-list --count HEAD` wie bei den Testbuilds der CI, auf dem Release-Merge-Commit von `main` bis zum `dev`-Commit (siehe [docs/releasing.md](docs/releasing.md)) und ergibt die Windows-Version `<version>.<build>`; Cavea zeigt sie als „X.Y.Z (build N)“, ein neuerer Build derselben Version ersetzt den installierten. Mit `-Ablage <Ordner>` (oder `CAVEA_BUILD_ABLAGE`) landen MSI, Zip und `Cavea-<version>.<build>-SHA256SUMS.txt` zusätzlich dort, ältere Builds bleiben liegen:

```powershell
.\tools\Baue-Paket.ps1 -Ablage F:\Repositories\Builds
```

Die Integrationstests gegen echtes Streamlink, libmpv und WebView2 sind als explizit markiert und laufen nur auf Anforderung, etwa mit `tests\Cavea.Wiedergabe.Tests\bin\Debug\net10.0-windows\Cavea.Wiedergabe.Tests.exe -explicit only`.

Das App-Symbol (Entwurf V1 „Blase“ der Latinum-App-Symbole: Sprechblase mit Play-Dreieck) erzeugt `tools\Erzeuge-Icon.ps1` über `tools\Erzeuge-Icon.py` (Python 3 mit Pillow; dort stehen Geometrie, Größen und Strichstärken) in `src\Cavea.App\Themen`: `Cavea.ico` (Kachel für Programmdatei, Fenster, Taskleiste und Installer), `Cavea.png` (README) und `AppSymbol.xaml` (Liniensymbol `Bild.AppSymbol` für die Titelleisten). Die erzeugten Dateien liegen im Repository; neu erzeugt werden sie nur, wenn sich das Symbol ändert.

## Erste Schritte

1. **API-Anmeldung:** Beim ersten Start zeigt Cavea einen Code; im Browser freigeben. Damit laufen Chat, Live-Status und Flüstern.
2. **Web-Anmeldung:** Unter *Einstellungen → Web-Anmeldung* einmal bei twitch.tv anmelden. Die Schattenplayer und das Kanalpunkte-Popout nutzen diese Anmeldung. Ohne sie zählt Twitch keine Punkte.
3. **Kanalliste:** Unter *Kanalliste verwalten* Kanäle hinzufügen oder aus deinen Follows importieren. Die Reihenfolge ist die Rangfolge für die Tracking-Plätze. Angemeldet zeigt die Seitenleiste nur, wer gerade live ist. Ohne API-Anmeldung kennt Cavea den Live-Status nicht und zeigt alle Kanäle zum Abspielen.

## Bedienung

| Taste | Wirkung |
|---|---|
| Strg+T | Kanal öffnen |
| Strg+W | Stream-Tab schließen |
| Strg+Tab / Strg+Umschalt+Tab | Nächster / vorheriger Stream-Tab |
| F11 / Esc | Vollbild an / aus |
| M | Ton des ausgewählten Streams an/aus |
| Strg+L | In die Chat-Eingabe |
| Strg+F4 | Chat-Tab schließen |

- **Multiview:** Einen Stream-Tab auf einen anderen ziehen; die Mitte des Ziels führt zusammen, der Rand sortiert nur um. Eine Kachel lässt sich wieder als eigener Tab lösen. Fokus- und Raster-Layout sind umschaltbar. Die ausgewählte Kachel (Klick ins Bild) hat Ton, und ihr Chat steht im Chat-Bereich.
- **Chat-Bereich:** Andockseite (links, rechts, oben, unten) und Größe sind einstellbar. Der Chat folgt dem Stream im Vordergrund; weitere Chat-Tabs für andere Kanäle lassen sich öffnen.
- **Tracking:** Zwei Tracking-Plätze. Platz 1 gehört dem Stream im Vordergrund, Platz 2 geht nach Rangfolge. „Platz 1 anheften“ legt Platz 1 für die laufende Sitzung fest. Die Statusleiste zeigt, ob Twitch zählt.
- **Yamtrack:** Unter *Einstellungen → Yamtrack* Adresse und API-Token der eigenen Yamtrack-Instanz (yamtrack-plus) eintragen, „Verbindung testen“ und einschalten. Cavea meldet dann die tatsächlich gesehenen Minuten je Kanal samt Kategorie. Jeder spielende Stream zählt für sich, auch jede Kachel im Multiview und stumme Streams, unabhängig von den Tracking-Plätzen. Ist Yamtrack nicht erreichbar, bleiben die Meldungen gespeichert und gehen später raus. Die Statusleiste zeigt, ob es klappt.
- **Autostart:** In *Kanalliste verwalten* je Kanal „Autostart“ ankreuzen (oder Leertaste). Geht der Kanal live, öffnet Cavea seinen Stream als Tab am Ende der Tab-Leiste, ohne den Stream im Vordergrund zu wechseln; ist noch kein Tab offen, kommt er nach vorn. Unter *Einstellungen → Wiedergabe* legt „Streams aus dem Autostart stumm starten“ fest, ob er stumm beginnt (Standard: ja). Es zählt nur das Live-Gehen, das Cavea selbst mitbekommt: Wer beim Start schon live ist, geht nicht auf, und ein geschlossener Stream bleibt zu, bis der Kanal das nächste Mal live geht.
- **Kanalpunkte einlösen:** Der Knopf am Stream öffnet das offizielle Twitch-Popout.
- **Lautstärke:** Jeder Stream hat seine eigene Lautstärke für die laufende Sitzung. Neue Streams starten mit der Standardlautstärke aus den Einstellungen.
- **Nur eine Instanz:** Ein zweiter Start holt das laufende Cavea-Fenster nach vorn, statt eine zweite App zu öffnen.
- **Kanal von außen öffnen:** `Cavea.exe --kanal <Name oder Twitch-Adresse>` öffnet den Kanal als Stream-Tab im Vordergrund (ist er schon offen, kommt sein Tab nach vorn), etwa `Cavea.exe --kanal papaplatte` oder `Cavea.exe --kanal https://www.twitch.tv/papaplatte`. Läuft Cavea schon, übernimmt das laufende Fenster den Kanal und der neue Start beendet sich gleich wieder. Startet Cavea erst, öffnet es den Kanal, sobald das Hauptfenster steht (nach Einrichtung und Anmeldung). Mehrere `--kanal` sind erlaubt (höchstens zehn), auch `--kanal=<…>`. Kanäle der Kanalliste öffnen sofort, andere löst Cavea über Twitch auf wie *Kanal öffnen* (Strg+T); gibt es den Kanal nicht oder ist Twitch nicht erreichbar, erklärt ein Hinweis warum. So öffnet Scry seine Twitch-Treffer in Cavea.
- **Mit Windows starten:** Unter *Einstellungen → Allgemein*. Cavea trägt sich im Run-Schlüssel des eigenen Windows-Kontos ein (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, Wert `Cavea`) und erscheint damit auch im Task-Manager unter „Autostart-Apps“. Nach einem Umzug von Cavea schreibt das nächste Speichern der Einstellungen den neuen Pfad.

## Daten und Logs

| Was | Wo |
|---|---|
| Einstellungen, Kanalliste samt Autostart | `%APPDATA%\Cavea\` |
| API-Zugang (DPAPI-verschlüsselt) | `%APPDATA%\Cavea\zugang.bin` |
| Client-ID, Yamtrack-Adresse und -Token (optional) | Windows-Anmeldeinformationsverwaltung, `apps/…` (früher `cavea/…`), siehe [Zugangsdaten](#zugangsdaten-aus-dem-windows-tresor) |
| App-Liste für Castellan (welche Einträge Cavea liest) | `%LOCALAPPDATA%\Latinum\credentials\cavea.json` |
| Start mit Windows | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, Wert `Cavea` |
| Yamtrack-Token (DPAPI-verschlüsselt) | `%APPDATA%\Cavea\yamtrack.bin` |
| Noch nicht gesendete Yamtrack-Meldungen | `%APPDATA%\Cavea\yamtrack-warteschlange.json` |
| WebView2-Profil (Web-Anmeldung) | `%LOCALAPPDATA%\Cavea\WebView2\` |
| Logs (täglich, 14 Tage) | `%LOCALAPPDATA%\Cavea\logs\` |
| Bild-Cache | `%LOCALAPPDATA%\Cavea\cache\` |
| Update-Stand (letzte Prüfung, gefundene Version) | `%LOCALAPPDATA%\Cavea\update.json` |
| Geladener Installer samt msiexec-Protokoll | `%LOCALAPPDATA%\Cavea\updates\` |
| GitHub-Token für Updates (optional) | Windows-Anmeldeinformationsverwaltung, `latinum/github/releases` |

## Fehlerbehebung

- **„libmpv fehlt“:** `tools\Get-Libmpv.ps1` ausführen und neu bauen.
- **„Streamlink nicht gefunden“:** Streamlink installieren oder den Pfad zu `streamlink.exe` in den Einstellungen setzen.
- **Stream bleibt „Offline“:** Der Kanal sendet nicht. Geht er wieder live, startet Cavea den Stream neu.
- **Tracking „zählt nicht“:** Die Web-Anmeldung prüfen. Die Statusleiste nennt den Grund.
