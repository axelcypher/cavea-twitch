# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). The section of a version is the text of its GitHub release.

## [Unreleased]

## [0.3.1] - 2026-12-12

### Changed

- **App icon:** The icon is now drawn transparent, without the dark tile, with the same margin as in all Latinum
  apps. The taskbar, the exe and the installer show the transparent icon.

## [0.3.0] - 2026-12-12

Cavea gets the new Latinum design "Latinum Glas", channel pictures in the sidebar and a new app icon. Cavea also
reports your Twitch watchtime to Yamtrack (yamtrack-plus).

### Added

- **Yamtrack scrobbling:** Every running stream tab and every multiview tile reports the minutes watched per channel
  to the tracker API of yamtrack-plus, together with the current category. Only actual playback counts; muted tiles
  count too. Requires yamtrack-plus with Twitch support (tracker API version 4).
- **Settings → Yamtrack** (*Einstellungen → Yamtrack*): on/off, address, token (DPAPI-encrypted), "Verbindung
  testen" (test connection) and "Token löschen" (delete token).
- **Status bar:** shows whether reporting to Yamtrack works.
- **Queue:** If Yamtrack cannot be reached, the minutes are kept and sent later, even after a crash.
- **Open a channel from outside:** `Cavea.exe --kanal <Name oder Twitch-Adresse>` opens the channel as a stream tab
  in the foreground; a Cavea that is already running takes it over. This lets Scry open Twitch results directly in
  Cavea.
- **Version with build number:** Settings → Updates and the update window show the installed version with its build
  number, e.g. "0.3.0 (build 412)". The "Vorabversionen" (pre-releases) channel offers only release candidates, no
  test builds.

### Changed

- **New design "Latinum Glas":** All windows (main window, chat, streams, settings and all secondary windows) use the
  shared design of the Latinum apps: a translucent window background over the desktop (acrylic, from Windows 11
  22H2), white accents, line icons, more compact buttons and rows. *Einstellungen → Durchscheinender
  Fensterhintergrund* (translucent window background) switches to an opaque surface.
- **Settings with navigation:** The sections are listed on the left; a click jumps to them.
- **Channel pictures:** The sidebar shows the channels' profile pictures instead of initials; the red live dot stays
  visible even when the sidebar is collapsed.
- **Chat:** Names in their Twitch colours, lightened so they are readable on the dark background.
- **New app icon.**

## [0.1.0] - 2026-10-25

First release of Cavea: Twitch streams in an embedded mpv with its own chat in one window, multiview, and shadow
players for watchtime, watch streaks and channel points.

### Added

- Stream tabs, multiview with focus and grid layout, the selected tile with sound and chat
- Chat with emotes from Twitch, 7TV, BTTV and FFZ (animated too), badges, replies, highlights, user cards and
  whispers
- Chat area dockable on any side of the window
- Two tracking slots with shadow players, foreground slot, ranking and session priority
- Channel points via the official Twitch popout
- Window without the Windows title bar, with snap layouts on Windows 11
