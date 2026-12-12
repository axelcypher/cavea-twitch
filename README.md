# <img src="src/Cavea.App/Themen/Cavea.png" width="32" height="32" alt="" /> Cavea

Windows app for watching Twitch streams: embedded mpv and its own chat in one window, with multiview and a dockable chat. Invisible shadow players make sure Twitch keeps recording watch time, watch streaks and channel points. Replaces the combination of mpv and Chatterino.

Glossary: [CONTEXT.md](CONTEXT.md) · Decisions: [docs/adr](docs/adr) · Architecture: [docs/architektur.md](docs/architektur.md) · Changes per version: [CHANGELOG.md](CHANGELOG.md)

## Download

[Releases](../../releases) contains, for each version, the installer `Cavea-<version>-win-x64.msi` (installs to `Program Files\Cavea`, with a Start menu entry; only this way can Cavea update itself, see [Updates](#updates)) and the same as a standalone package `Cavea-<version>-win-x64.zip` (with .NET runtime and libmpv): unpack, start `Cavea.exe`. `SHA256SUMS.txt` contains the checksums of both files. You still need Streamlink, WebView2 and your own Twitch application (see below). The `.sig` next to it is a signature in the format of the Tauri updater; the public key is in [docs/cavea-signatur.pub](docs/cavea-signatur.pub).

<a id="signatur"></a>

### Signature

`Cavea.exe`, Cavea's own assemblies (`Cavea*.dll`) and the MSI are signed with Authenticode, using the **self-issued** code signing certificate **Latinum** (`CN=Latinum`) shared by all Latinum apps (Tessera, Castellan, Cavea, Scry, Fenestra), and with a timestamp; test builds as well. Releases up to 0.1.0 are unsigned. The .NET runtime files carry Microsoft's signature, libmpv remains unsigned. Windows does not know the certificate: SmartScreen warns about the downloaded MSI („Weitere Informationen“ (More info), then „Trotzdem ausführen“ (Run anyway)), and User Account Control names an unknown publisher as long as you do not trust the certificate. The signature still shows that the file is unchanged since signing and comes from this certificate:

```powershell
$signatur = Get-AuthenticodeSignature .\Cavea-<version>-win-x64.msi
$signatur.SignerCertificate.Thumbprint
$signatur.Status
```

The thumbprint must be `ACBC5CA496DA5A78048D7257EFC973874D5233E3`. The status is `UnknownError` as long as Windows does not trust the certificate, `Valid` afterwards. `NotTrusted` means: the certificate is blocked on this PC (store *Nicht vertrauenswürdige Zertifikate* (Untrusted Certificates)); `HashMismatch` or `NotSigned` mean: damaged or not the signed file.

**Optionally trust the certificate** (only if you trust the source; Windows then trusts **everything** signed with this certificate, i.e. all Latinum apps, and names *Latinum* as the publisher). In a PowerShell with administrator rights, in the download folder:

```powershell
$signatur = Get-AuthenticodeSignature .\Cavea-<version>-win-x64.msi
if ($signatur.SignerCertificate.Thumbprint -ne 'ACBC5CA496DA5A78048D7257EFC973874D5233E3') { throw 'Falsches Zertifikat.' }
Export-Certificate -Cert $signatur.SignerCertificate -FilePath latinum-codesign.cer
Import-Certificate -FilePath latinum-codesign.cer -CertStoreLocation Cert:\LocalMachine\Root
Import-Certificate -FilePath latinum-codesign.cer -CertStoreLocation Cert:\LocalMachine\TrustedPublisher
```

The certificate is then listed under „Vertrauenswürdige Stammzertifizierungsstellen“ (Trusted Root Certification Authorities; a self-issued certificate is its own root certification authority) and „Vertrauenswürdige Herausgeber“ (Trusted Publishers). If you already trust it for another Latinum app, there is nothing to do. To undo: delete it from both folders in `certlm.msc`. The same public certificate is in the repository as [docs/latinum-codesign.cer](docs/latinum-codesign.cer). The updater checks the MSI against `SHA256SUMS.txt`, not its signature.

Releases are built by `.github/workflows/release.yml` when the release PR from `dev` to `main` is merged (or on a tag `v*`, or manually): test, build the package and MSI from the same publish folder and sign them with the Latinum certificate (secrets `LATINUM_SIGN_PFX_BASE64` and `LATINUM_SIGN_PASSWORD`), write `SHA256SUMS.txt`, sign the zip with the secrets `TAURI_SIGNING_PRIVATE_KEY` and `TAURI_SIGNING_PRIVATE_KEY_PASSWORD`, create tag and release (via the shared building block `github-release` from `axelcypher/ci-workflows`; the release text is the version's section from [CHANGELOG.md](CHANGELOG.md)). The Windows version of the MSI is `X.Y.Z.<build>` (without pre-release suffix). Branches, test builds, build number and the rule for when a release is due: [docs/releasing.md](docs/releasing.md).

## Requirements

- Windows 10 or 11 (x64) with the WebView2 runtime (preinstalled on Windows 11)
- [Streamlink](https://streamlink.github.io/) 8.x (tested with 8.6.2), in the `PATH` or with a configured path
- libmpv: `tools\Get-Libmpv.ps1` downloads `libmpv-2.dll` from the mpv-dev package of shinchiro/mpv-winbuild-cmake into `lib\` and verifies the SHA-256 checksum
- To build: .NET 10 SDK

## Register a Twitch application

Cavea signs in with your own Twitch application (device code flow, no client secret needed):

1. Register an application at [dev.twitch.tv/console](https://dev.twitch.tv/console).
2. Client type **Public**, OAuth redirect URL `http://localhost`.
3. Enter the client ID on Cavea's first start. Afterwards it is in the settings.

## Credentials from the Windows vault

Like the other Latinum apps (Scry, Tessera, Castellan), Cavea can optionally read the client ID, Yamtrack address and Yamtrack token from the Windows Credential Manager (the "Windows vault"), from generic entries of the signed-in user (the value is in the password). You enter the Vault access once in Castellan; Castellan then fills the entries from Vault. Cavea itself never reads Vault.

The names follow the shared rule `<mount>/<pfad>/<FELD>` (`<mount>/<path>/<FIELD>`); the default paths are defined in one place in the code (`src/Cavea.Core/Anmeldedaten/Zugangstabelle.cs`):

| Entry in the Windows vault | Source in Vault | Content | old name (fallback) |
|---|---|---|---|
| `apps/windows/cavea/oauth/CLIENT_ID` | `apps/windows/cavea/oauth#CLIENT_ID` | Client ID of your own Twitch application | `cavea/twitch/clientid` |
| `apps/server/yamtrack/api-cavea/URL` | `apps/server/yamtrack/api-cavea#URL` | Address of the Yamtrack instance, e.g. `https://yamtrack.example.org` | `cavea/yamtrack-plus/url` |
| `apps/server/yamtrack/api-cavea/TOKEN` | `apps/server/yamtrack/api-cavea#TOKEN` | API token for Yamtrack | `cavea/yamtrack-plus/apitoken` |
| `latinum/github/releases` | `apps/extern/github/latinum-releases-read#TOKEN` | Token for updates (see [Updates](#updates)) | |

If a default entry is missing, Cavea falls back to the old name. For each credential, a custom entry can be set under *Einstellungen* (Settings) (field „Eintrag im Windows-Tresor …“ (Windows vault entry …), empty means default; the placeholder names the Vault source of the default, e.g. „Standard: apps/windows/cavea/oauth#CLIENT_ID“):

- `vault:<mount>/<pfad>#<FELD>`: a different Vault path; Cavea reads the entry `<mount>/<pfad>/<FELD>` that Castellan fills from exactly this path. If it names exactly the default path, it counts as the default.
- `credman:apps/<pfad>/<FELD>`: a name following the naming rule (first segment exactly `apps`, at least three segments, path and field as with `vault:`) counts like `vault:apps/<pfad>#<FELD>`: Castellan fills it, and it is in the app list. If it is exactly the default entry, the field counts as the default (including the old name as fallback). Any other name under `apps/` (such as the placeholder `apps/<pfad>#<FELD>` typed in literally, or `Apps/…`) is invalid; the message names both correct spellings.
- `credman:<Name>`: any other, manually maintained entry; Castellan does not take care of it.

What is in the vault takes precedence: the fields in the settings are then locked and show where the value comes from; the first-start setup is skipped along with the client ID. None of this is stored in Cavea. Cavea reads the entries at startup; changes (including to custom entries) take effect after a restart. Yamtrack is still switched on under *Einstellungen → Yamtrack* (Settings → Yamtrack); address and token may stay empty, then they come from the vault, and a notice names the entries that are still missing. Likewise, the first-start setup and the updates status card name the missing entry.

**App list for Castellan:** Cavea writes the entries it currently reads to `%LOCALAPPDATA%\Latinum\credentials\cavea.json` (at startup and after every change to the settings, only if the content changed): the client ID, Yamtrack address and token only with Yamtrack switched on, and the update token; manually maintained `credman:` entries outside the naming rule are not included. A test (`AbgleichTests`) checks, for every credential in every form of reference and for the update token, that the entry Cavea reads is in the list with the same name and the same Vault source. Castellan reads all lists in this folder and creates the entries if automatic sync is switched on there. Values are never in it.

**Without Castellan**, *Einstellungen → Zugangsdaten* (Settings → Credentials) shows each entry of the list with the state „Vorhanden“ (Present) or „Fehlt“ (Missing); „Wert speichern …“ (Save value …) creates it manually (masked input, user `latinum`, only names from Cavea's list), „Neu prüfen“ (Check again) reads the states again. The same works with `cmdkey`, which prompts for the password:

```powershell
cmdkey /generic:apps/windows/cavea/oauth/CLIENT_ID /user:latinum /pass
```

## Updates

Cavea checks for new versions itself (under *Einstellungen → Updates* (Settings → Updates)): **Aus** (Off), **Releases** (default) or **Vorabversionen** (Pre-releases; also `-rc`, `-beta` …; test builds never come through the updater), plus the check interval in hours (1–720, default 6). The first check happens one minute after startup, after an error sooner (from 2 minutes, growing up to the interval). „Jetzt prüfen“ (Check now) checks immediately.

If a newer version is available, a bar appears in the main window once per version, followed by an entry in the status bar. „Installieren …“ (Install …) shows the release notes; after confirmation, Cavea downloads the MSI to `%LOCALAPPDATA%\Cavea\updates\`, checks it against `SHA256SUMS.txt` from the same release and starts `msiexec /i … /passive /norestart` (log `install-<version>.log` next to it). The installer closes Cavea and restarts it afterwards. If Cavea does not run from the MSI installation (e.g. from the zip), the same button opens the release page. If Cavea runs as administrator, it does not install by itself.

The repository is private. Cavea reads the access on every check from the Windows Credential Manager, from the generic entry `latinum/github/releases` (the token is in the password; a fine-grained token with "Contents: Read" on `axelcypher/cavea-twitch` is enough):

```powershell
cmdkey /generic:latinum/github/releases /user:latinum /pass
```

The token is only sent to `api.github.com`; the files come via the API's asset addresses, and Cavea follows the redirect to GitHub's storage itself and without the token. If it is missing, the status card reports „Das Repository ist privat: Token in der Anmeldeinformationsverwaltung unter `latinum/github/releases` hinterlegen“ (The repository is private: store a token in Credential Manager under `latinum/github/releases`); an invalid token shows „Token ungültig oder abgelaufen“ (Token invalid or expired).

## Build, test, run

```powershell
.\tools\Get-Libmpv.ps1
dotnet build Cavea.slnx -c Release
dotnet test --solution Cavea.slnx
dotnet run --project src\Cavea.App -c Release
```

Installer and package are built by `tools\Baue-Paket.ps1`: `artifacts\release\Cavea-<version>.<build>-windows-x64.msi` (WiX, installs to `Program Files\Cavea` with a Start menu entry), the same as a `.zip` to unpack, and `SHA256SUMS.txt`. The build number is `git rev-list --count HEAD` as for the CI test builds, on the release merge commit of `main` up to the `dev` commit (see [docs/releasing.md](docs/releasing.md)), and yields the Windows version `<version>.<build>`; Cavea shows it as "X.Y.Z (build N)", and a newer build of the same version replaces the installed one. With `-Ablage <Ordner>` (or `CAVEA_BUILD_ABLAGE`), MSI, zip and `Cavea-<version>.<build>-SHA256SUMS.txt` are additionally placed in that folder; older builds are kept:

```powershell
.\tools\Baue-Paket.ps1 -Ablage F:\Repositories\Builds
```

The integration tests against real Streamlink, libmpv and WebView2 are marked as explicit and only run on request, e.g. with `tests\Cavea.Wiedergabe.Tests\bin\Debug\net10.0-windows\Cavea.Wiedergabe.Tests.exe -explicit only`.

The app icon (draft V1 "Blase" (bubble) of the Latinum app icons: speech bubble with play triangle) is generated by `tools\Erzeuge-Icon.ps1` via `tools\Erzeuge-Icon.py` (Python 3 with Pillow; geometry, sizes and stroke widths are defined there) into `src\Cavea.App\Themen`: `Cavea.ico` (white line icon on a transparent background, without a tile, for executable, window, taskbar and installer), `Cavea.png` (README) and `AppSymbol.xaml` (line icon `Bild.AppSymbol` for the title bars). The generated files are in the repository; they are only regenerated when the icon changes.

## Getting started

1. **API sign-in:** On first start, Cavea shows a code; approve it in the browser. This enables chat, live status and whispers.
2. **Web sign-in:** Under *Einstellungen → Web-Anmeldung* (Settings → Web sign-in), sign in to twitch.tv once. The shadow players and the channel points popout use this sign-in. Without it, Twitch counts no points.
3. **Channel list:** Under *Kanalliste verwalten* (Manage channel list), add channels or import them from your follows. The order is the ranking for the tracking slots. When signed in, the sidebar only shows who is live right now. Without the API sign-in, Cavea does not know the live status and shows all channels for playback.

## Usage

| Key | Action |
|---|---|
| Ctrl+T | Open channel |
| Ctrl+W | Close stream tab |
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous stream tab |
| F11 / Esc | Fullscreen on / off |
| M | Sound of the selected stream on/off |
| Ctrl+L | Jump to the chat input |
| Ctrl+F4 | Close chat tab |

- **Multiview:** Drag a stream tab onto another; the center of the target merges, the edge only reorders. A tile can be detached again as its own tab. Focus and grid layout can be toggled. The selected tile (click into the picture) has sound, and its chat is shown in the chat area.
- **Chat area:** Docking side (left, right, top, bottom) and size are configurable. The chat follows the stream in the foreground; further chat tabs for other channels can be opened.
- **Tracking:** Two tracking slots. Slot 1 belongs to the stream in the foreground, slot 2 goes by ranking. „Platz 1 anheften“ (Pin slot 1) fixes slot 1 for the current session. The status bar shows whether Twitch is counting.
- **Yamtrack:** Under *Einstellungen → Yamtrack*, enter the address and API token of your own Yamtrack instance (yamtrack-plus), „Verbindung testen“ (Test connection) and switch it on. Cavea then reports the minutes actually watched per channel, including category. Every playing stream counts on its own, including every tile in multiview and muted streams, independently of the tracking slots. If Yamtrack is unreachable, the reports are kept and sent later. The status bar shows whether it works.
- **Autostart:** In *Kanalliste verwalten*, tick „Autostart“ per channel (or press Space). When the channel goes live, Cavea opens its stream as a tab at the end of the tab bar without changing the stream in the foreground; if no tab is open yet, it comes to the front. Under *Einstellungen → Wiedergabe* (Settings → Playback), „Streams aus dem Autostart stumm starten“ (Start autostart streams muted) determines whether it starts muted (default: yes). Only going live that Cavea itself notices counts: a channel that is already live at startup does not open, and a closed stream stays closed until the channel goes live the next time.
- **Redeem channel points:** The button on the stream opens the official Twitch popout.
- **Volume:** Each stream has its own volume for the current session. New streams start with the default volume from the settings.
- **Single instance:** A second start brings the running Cavea window to the front instead of opening a second app.
- **Open a channel from outside:** `Cavea.exe --kanal <Name oder Twitch-Adresse>` (name or Twitch address) opens the channel as a stream tab in the foreground (if it is already open, its tab comes to the front), e.g. `Cavea.exe --kanal papaplatte` or `Cavea.exe --kanal https://www.twitch.tv/papaplatte`. If Cavea is already running, the running window takes over the channel and the new start exits right away. If Cavea is just starting, it opens the channel as soon as the main window is up (after setup and sign-in). Multiple `--kanal` are allowed (at most ten), also `--kanal=<…>`. Channels from the channel list open immediately; Cavea resolves others via Twitch like *Kanal öffnen* (Open channel) (Ctrl+T); if the channel does not exist or Twitch is unreachable, a notice explains why. This is how Scry opens its Twitch results in Cavea.
- **Start with Windows:** Under *Einstellungen → Allgemein* (Settings → General). Cavea registers itself in the Run key of your own Windows account (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `Cavea`) and thus also appears in Task Manager under „Autostart-Apps“ (Startup apps). After Cavea is moved, the next save of the settings writes the new path.

## Data and logs

| What | Where |
|---|---|
| Settings, channel list including autostart | `%APPDATA%\Cavea\` |
| API access (DPAPI-encrypted) | `%APPDATA%\Cavea\zugang.bin` |
| Client ID, Yamtrack address and token (optional) | Windows Credential Manager, `apps/…` (formerly `cavea/…`), see [Credentials](#credentials-from-the-windows-vault) |
| App list for Castellan (which entries Cavea reads) | `%LOCALAPPDATA%\Latinum\credentials\cavea.json` |
| Start with Windows | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `Cavea` |
| Yamtrack token (DPAPI-encrypted) | `%APPDATA%\Cavea\yamtrack.bin` |
| Yamtrack reports not yet sent | `%APPDATA%\Cavea\yamtrack-warteschlange.json` |
| WebView2 profile (web sign-in) | `%LOCALAPPDATA%\Cavea\WebView2\` |
| Logs (daily, 14 days) | `%LOCALAPPDATA%\Cavea\logs\` |
| Image cache | `%LOCALAPPDATA%\Cavea\cache\` |
| Update state (last check, version found) | `%LOCALAPPDATA%\Cavea\update.json` |
| Downloaded installer including msiexec log | `%LOCALAPPDATA%\Cavea\updates\` |
| GitHub token for updates (optional) | Windows Credential Manager, `latinum/github/releases` |

## Troubleshooting

- **„libmpv fehlt“ (libmpv missing):** Run `tools\Get-Libmpv.ps1` and rebuild.
- **„Streamlink nicht gefunden“ (Streamlink not found):** Install Streamlink or set the path to `streamlink.exe` in the settings.
- **Stream stays „Offline“:** The channel is not broadcasting. When it goes live again, Cavea restarts the stream.
- **Tracking „zählt nicht“ (not counting):** Check the web sign-in. The status bar names the reason.
