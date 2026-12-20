# Stalker GAMMA Linux GUI

A desktop app (Avalonia, .NET 10) that downloads, installs, updates and plays
[S.T.A.L.K.E.R. G.A.M.M.A.](https://stalker-gamma.com) on Linux, without a terminal. It was made
on Arch/CachyOS; the AppImage runs on other x86_64 distros and on the Steam Deck.

![The PLAY page: one Play button that launches GAMMA through Steam, folder shortcuts, and the last crash ready to copy for Discord](docs/images/play-page.png)

The install engine is vendored from
[FaithBeam/stalker-gamma-cli](https://github.com/FaithBeam/stalker-gamma-cli) 1.52.0 (see
`VENDORED.md`), so the app and the CLI install the same way and share their profiles.

## Getting started

1. Download `StalkerGammaGui-x86_64.AppImage` from the
   [latest release](https://github.com/pl0xuee/stalker-gamma-linux-gui/releases/latest).
2. Make it executable (`chmod +x StalkerGammaGui-x86_64.AppImage`, or tick "Allow executing" in
   the file's properties) and open it.
3. On **Install**, pick where GAMMA goes and press **Install GAMMA**. When it's done, press
   **Play** on the PLAY page.

You need Steam, a Proton (Valve's Proton works; GE-Proton can be downloaded from the Steam page)
and protontricks. The Steam page tells you what's missing and how to install it on your distro.

## What it does

The side menu follows the order you'll use it.

### PLAY

- One big button that always does the next right thing: **Install GAMMA**, **Resume install**,
  **Add to Steam** or **Play**. Play starts GAMMA through Steam with the Proton you picked.
- Status at a glance: the installed GAMMA version, whether updates are waiting, the Steam
  shortcut and Proton, and how much disk the install uses.
- **Last crash**: if the game crashed in the last two weeks, the crash log is shown on the page.
  **Copy for Discord** copies it in the form GAMMA support asks for in #help.
- Shortcuts to the GAMMA, Anomaly, saves and Proton prefix folders.

### Install

- Choose the install location (Anomaly, GAMMA and the download cache go in one folder).
- Checks free disk space first (GAMMA needs about 140 GB), warns about NTFS and exFAT drives,
  which Proton can't run games from reliably, and refuses folders that overlap.
- Keeps going if your connection drops, and picks up where it left off after a failed or
  cancelled install: **Resume** reuses the options the install was started with.
- **Advanced** holds the rest: install from an **offline archive** (`.tar`, made on the Tools
  page) or an existing download cache, Minimal install, mirrors, keeping your `user.ltx` and MCM
  settings, and download threads for one run.
- Can add the game to Steam when it's done (Steam restarts once).

### Steam

- Adds GAMMA to your Steam library as a non-Steam game and sets its Proton.
- Finds Valve's Proton (Experimental, Hotfix and numbered versions, in every Steam library),
  GE-Proton and proton-cachyos. **Download GE-Proton** fetches the latest release and checks its
  checksum.
- Installs the game's Windows components with protontricks: a native install or the Flatpak
  (`com.github.Matoking.protontricks`), which the app gives access to your Steam and GAMMA
  folders. **Extra compatibility components** (`quartz` and `dx8vb`, for a few mods' videos and
  old scripts) are on by default; untick them to skip `quartz`'s 1.4 GB download.
- **Repair prerequisites** reinstalls those components without restarting Steam; **Remove from
  Steam…** takes the shortcut out, optionally with its Proton prefix.
- **Launch options**: open Mod Organizer or go straight into the game, GameMode, MangoHud and the
  Proton debug log when they're installed, plus your own options. The page shows the exact line
  Steam will use.
- Flatpak or Snap Steam: the page shows the values to enter by hand, each with a Copy button.

### Updates

- Checks for GAMMA updates in the background (at most every 6 hours, and only when nothing else
  is running) and shows how many are waiting on PLAY. Turn it off in Settings.
- **What's new** lists the GAMMA commits since your install.
- **Apply updates** only re-extracts what changed. **Back up saves first** makes a backup of
  your saves and settings before it starts.

### Mods and MO2 Profiles

- Turn mods on or off, filter the list, and choose which Mod Organizer profile you're editing.
- **Remove from profile** takes a mod off the list; **Delete files from disk…** removes it for
  good and tells you which other profiles still use it.
- While Mod Organizer is running, nothing here writes to its files, because MO2 would overwrite
  the changes when it closes. Close MO2 first and the page unlocks.
- MO2 Profiles: switch the profile Mod Organizer opens, duplicate one, or delete one that isn't
  in use.

### Tools

- **Verify Anomaly files** and **Verify GAMMA** (missing mods, damaged downloads, a wrong game
  path in Mod Organizer), with a repair for what they find.
- **Backups** of your saves and settings: back up now, restore (your current saves are backed up
  first), and keep the last N.
- **Find outdated archives** lists downloads GAMMA no longer uses, so you can delete them and
  free up space.
- **Create offline archive…** packs the download cache into one `.tar` to reinstall from later
  or on another computer.
- Game fixes: purge the shader cache, remove ReShade.

### Settings

- **Profiles**: the folders of each install, the Mod Organizer profile, downloads at once and
  where GAMMA downloads from. Edits are kept apart until you press **Save**.
- **Application**: background update checks (on by default), a notification when long tasks
  finish, updates of this app with **What's new**, **Add to application menu** when you run the
  AppImage, and **Copy diagnostics** for bug reports (never includes your ModDB cookie).
- **Network**: two ways past Cloudflare when ModDB blocks downloads. Paste your browser's
  `cf_clearance` cookie and User-Agent (**Forget** deletes them), or use a
  `stalker-gamma-cli-server` you run.

### Where settings are stored

Everything is in `~/.config/stalker-gamma/`:

- `settings.json`: install profiles, shared with the stalker-gamma CLI, so either can use the
  other's installs.
- `gui-settings.json`: settings only this app uses (Steam choices, update checks, the ModDB
  clearance). Only your user can read it.
- `logs/stalker-gamma-gui.log`: the app's log, for bug reports.

## Steam Deck

1. Switch to **Desktop Mode**, download the AppImage, make it executable in Dolphin (Properties,
   Permissions, "Is executable") and open it. In Settings, **Add to application menu** puts it in
   the launcher.
2. Install **Protontricks** from **Discover** (it's the Flatpak). The app finds it and gives it
   access to your Steam and GAMMA folders.
3. Install GAMMA, then add it to Steam from the Steam page. Do this in Desktop Mode: the app
   restarts Steam, which it can't do when Steam started it.
4. Go back to **Game Mode**; GAMMA is in your library under Non-Steam.

Install to the internal drive or an ext4 SD card. Proton can't run GAMMA reliably from an exFAT
card, and the Install page warns you if the folder is on one.

## Building from source

Needs the .NET 10 SDK, plus `gcc`, `g++` and `make`: `setup-deps.sh` builds the 7-Zip library
(`7z.so`) from source, since 7-Zip only publishes the `7zz` executable for Linux. At runtime
nothing extra is needed (no `unzip`/`tar`/`7z` on your PATH). For distro packages: without a
bundled `7z.so` the app uses the system's 7-Zip 23 or later (`/usr/lib/7zip/7z.so` and similar),
`STALKER_GAMMA_7Z_PATH` overrides which 7-Zip library is loaded, and without a bundled
`cacert.pem` it uses the system's CA certificates.

```sh
scripts/setup-deps.sh    # fetch libcurl-impersonate and cacert.pem, build 7z.so, into .deps/
dotnet build
cp -r .deps/. src/StalkerGamma.Gui/bin/Debug/net10.0/
dotnet run --no-build --project src/StalkerGamma.Gui
dotnet test StalkerGamma.Gui.slnx    # the tests don't need .deps/
```

## AppImage

```sh
scripts/build-appimage.sh    # produces StalkerGammaGui-x86_64.AppImage
```

`VERSION=1.2.3 scripts/build-appimage.sh` stamps a version; without it the build uses the
version in `Directory.Build.props`.

`scripts/gen-steam-grid.sh` re-renders the Steam artwork and the icon PNGs from
`packaging/icon.svg`.

### Releasing

Pushing a `vX.Y.Z` tag builds the AppImage and publishes a GitHub release. The release is only
published when these agree:

- the `<Version>` in `Directory.Build.props` is `X.Y.Z`;
- `CHANGELOG.md` has a `## vX.Y.Z` section, which becomes the release notes;
- `packaging/StalkerGammaGui.AppDir/usr/share/metainfo/io.github.pl0xuee.StalkerGammaGui.appdata.xml`
  has a `<release version="X.Y.Z" date="…">` entry.

License: GPL-3.0 (see `LICENSE`).
