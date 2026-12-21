# Changelog

All notable changes to this project are documented here. The release workflow publishes the
matching version's section as the GitHub release notes, so keep the headings as `## vX.Y.Z`.

## v0.3.2

### Fixed
- **Steam setup on current Steam clients.** Repair prerequisites failed for every component
  with `FileNotFoundError: ... appcache/appinfo.vdf`. Steam's November 2026 client no longer
  has that file, and protontricks older than 1.15.1 crashes looking for it. Setup now tells
  protontricks which Proton to use, so it doesn't look, and works with older protontricks too.
  The copyable protontricks command on the Steam page includes the same setting.
- If protontricks itself crashes, setup stops after the first try and says to update
  protontricks, instead of retrying every component.

## v0.3.1

### Fixed
- **Steam setup: Windows components.** Repair prerequisites could fail with every component
  listed as not installed, and always told you to check your internet connection. winetricks
  stops at the first component that fails, so installing all eight in one go left the rest
  uninstalled. They now install one at a time, each with a second try, and the others still
  install when one fails. The error says what actually went wrong (the shortcut or Proton
  version can't be found, the disk is full, a download failed or didn't match its checksum)
  and quotes protontricks' last message otherwise, and the progress line shows which component
  is installing ("Installing d3dx9 (5 of 8)").

## v0.3.0

### Added
- **PLAY page.** The app now opens on PLAY once GAMMA is installed. One button does the next
  thing: **Install GAMMA**, **Resume install**, **Add to Steam** or **Play** (through Steam, with
  the Proton you picked). Cards show the installed version, waiting updates, the Steam shortcut
  and Proton (with **Repair** when Windows components are missing), and disk use, with a warning
  under 20 GB free. A crash from the last two weeks gets its own card with **Copy for Discord**,
  and shortcuts open the GAMMA, Anomaly, saves and Proton prefix folders.
- **Tools page.** Everything for looking after an install in one place:
  - **Verify Anomaly** and **Verify GAMMA** (missing mods, damaged downloads, a wrong game path
    in Mod Organizer), with a repair for what they find.
  - **Backups** of your saves, game settings, MCM settings and mod list: back up now, restore
    (your current saves are backed up first), keep the last N.
  - **Find outdated archives** lists downloads this GAMMA no longer uses so you can free up space.
  - **Create offline archive…** packs the download cache into one file to reinstall from later,
    or on a PC without internet (Install > Advanced > Install source > Offline archive).
  - Purge the shader cache and delete ReShade, moved here from Install.
- **Background update checks.** GAMMA updates are checked every 6 hours and app updates every
  24 hours, only while nothing else runs. The number waiting shows on the Updates menu entry,
  and a new app release can be installed from its alert with **Update & restart**. Turn the checks
  off in Settings.
- **What's new** on the Updates page lists the GAMMA changes since your install before you apply
  them. **Back up saves first** makes a backup before an update starts, and an update that
  stopped part way can be resumed.
- **ModDB browser clearance.** When Cloudflare blocks ModDB downloads, paste your browser's
  `cf_clearance` cookie and User-Agent in Settings > Network. They're saved only on this computer,
  readable only by you, and **Forget** deletes them.
- **Add to application menu** in Settings puts the AppImage in your launcher (offered once on
  first start). **Copy diagnostics** copies versions, paths and the end of the log for a bug
  report, never your ModDB cookie.
- **Desktop notification** when a long install or update finishes while you're in another window.
- **Steam page:**
  - Finds Valve's Proton (Experimental, Hotfix and numbered versions, in every Steam library) as
    well as GE-Proton and proton-cachyos. **Download GE-Proton** fetches the latest release.
  - Works with the Flatpak protontricks from your software centre and gives it access to your
    Steam and GAMMA folders.
  - **Launch options**: open Mod Organizer or go straight into the game, GameMode, MangoHud, the
    Proton debug log and your own options, with the exact line Steam will use.
  - **Repair prerequisites** reinstalls the Windows components without restarting Steam;
    **Remove from Steam…** takes the shortcut out.
  - Flatpak or Snap Steam gets the values to enter by hand, each with a Copy button.
- **Settings page** rebuilt: a profile editor that keeps edits apart until you press **Save**,
  plus Application (updates, notifications, app menu, diagnostics) and Network sections.
- **Mods** groups mods under their Mod Organizer separators, each with an on count.
  **Remove from profile** takes a mod off the list; **Delete files…** deletes its folder and says
  which other profiles still use it. Nothing is written while Mod Organizer is open.
- **MO2 Profiles** shows which profile Mod Organizer opens and which one GAMMA updates install
  into, and duplicates a profile inline.

### Changed
- **A new look.** Every page uses one design: a full-height side menu with eight entries (PLAY,
  Install, Steam, Updates, Mods, MO2 Profiles, Tools, Settings), line icons instead of emoji,
  clear headers, and a status bar with progress, Cancel and a Log button. The activity log is a
  resizable pane at the bottom that never opens by itself; a dot on Log means there's an error
  you haven't seen.
- **Confirmations appear inside the window** over a dimmed page, with focus on the safe choice.
  Escape or a click outside cancels. They used to open as a separate window that some desktops
  drew without a border or keyboard focus.
- The window remembers its size, position and maximised state. Closing it during an install or
  update asks first and stops the run cleanly. Below 1000 px wide the side menu folds to icons.
- **Install page**: a one-click card for each state (fresh, resume, running, installed) and a disk
  check before the run. It needs about 140 GB, warns about NTFS and exFAT drives, and refuses
  folders that overlap. Your Advanced choices are remembered.
- **Windows components** now include `d3dcompiler_43`. `quartz` and `dx8vb`, needed by a few
  mods' videos and old scripts, stay on by default. Untick "Extra compatibility components" on
  the Steam page to skip `quartz`'s 1.4 GB download. The choice is saved per GAMMA folder and
  used by the one-click install too.
- Error messages are plain advice for the page you're on (for example a full disk, a blocked
  ModDB or a dropped connection), with the details one click away.
- **Engine updated to stalker-gamma-cli 1.52.0** (from 1.47.0):
  - Applying an update can leave an installed Mod Organizer alone.
  - Mod Organizer downloads from fixed release URLs, with a checksum check, and is retried like
    an addon.
  - A `gamma/downloads` folder that isn't a link to the cache is linked again.
  - Without a bundled 7-Zip the app uses the system's 7-Zip 23 or later;
    `STALKER_GAMMA_7Z_PATH` overrides which one loads.
  - curl-impersonate 2.3.3 (security release).
- The app has a new icon, and its Steam artwork is made at Steam's exact sizes. The desktop entry
  and the new AppStream metainfo use the id `io.github.pl0xuee.StalkerGammaGui`, so software
  centres can match the app.

### Fixed
- The download size no longer reads "142 MB of 142 MB" while more is still coming in.
- A host that can't be resolved (DNS) no longer keeps the install in the 30/60/120 s retry loop.
- An empty or relative `XDG_CONFIG_HOME` could make the app write its settings into the folder
  it was started from.
- A `settings.json` written by a newer CLI keeps the keys this app doesn't know. A damaged one is
  backed up before it's replaced, and one that can't be read is never overwritten.
- Two settings saves close together could leave the older one on disk.
- Turning a mod on or off no longer writes back a mod list an install or update changed since the
  Mods page loaded it. Toggles edit the file as it is on disk, and Mods and MO2 Profiles reload
  when a run ends.
- Pruning old archives keeps every Mod Organizer archive, and the game path check accepts Mod
  Organizer's paths whether their backslashes are doubled or not.

## v0.2.0

### Added
- **Keeps going if your connection drops.** If a download fails because the connection dropped
  (Wi-Fi blip, switching VPN servers), the install waits 30 s / 60 s / 120 s and picks up where it
  left off instead of stopping. Untick "Keep going if my connection drops" on the Install page to
  turn it off. Press Cancel to stop the wait.
- **Resume finishes what one-click started.** Resuming an interrupted one-click install now ends
  with the Steam setup too (before, it only finished the download). If a Steam requirement isn't
  met at that point, the download still finishes and you're told to run setup from the Steam page.
- Clear end-of-run message on the Install page ("All done! Open Steam and press Play…", or what to
  do next if it stopped).

### Changed
- **Easier to find your way around.**
  - The Install page leads with the one-click button; install location, advanced options and
    tools are tucked into a collapsible section, and every option has a plain-language tooltip.
  - The side menu follows the order you'll use it (Install, Steam, Updates, Mods, MO2 Profiles,
    Settings) with a one-line hint under each.
  - Settings, Mods and MO2 Profiles are locked (with a note saying why) while an install or update
    runs, so edits can't clash with it.
- A timeout during an install is now reported as a failure with the real error, instead of
  looking like you pressed Cancel.
- **Engine updated to stalker-gamma-cli 1.47.0** (from 1.40.0). What that brings:
  - **Stalled downloads fail instead of hanging forever.** A ModDB/curl request that can't connect
    within 30 s, or receives nothing for 60 s, now fails, so a dead mirror can't freeze an install.
  - **Every broken addon is retried.** Addons that fail are retried after the rest finish, and the
    error lists every addon that still failed (instead of stopping at the first one). Each failure
    is logged as a warning as it happens.
  - **Archives are extracted in-process with the 7-Zip library.** `unzip` and `tar` are no longer
    needed and are no longer part of the startup dependency check; the AppImage bundles `7z.so`
    instead of the `7zz` executable.
  - **Fixed addons whose files contain `~`** failing to extract, plus several install and cancel
    fixes (cancelling no longer leaves a half-copied addon behind as "done").
  - **Reinstalling Anomaly over GAMMA keeps GAMMA's files.** "Install Anomaly" now puts back the
    GAMMA files (e.g. its executables) that Anomaly's archive overwrites.
  - **Update check follows your profile's repo URLs and branches**, compares against the commit
    that was actually installed, and skips (with a log line) a repo it can't reach instead of
    reporting a bogus update.
  - Downloads are hardened (hash checks, disk-space check, resumable mirror downloads); the
    progress count no longer lags one addon behind.
- Building from source now needs `gcc`, `g++` and `make` (`scripts/setup-deps.sh` compiles
  `7z.so` from 7-Zip 26.06, as upstream does).
- Avalonia 12.2.1; CI actions updated to current releases (Node 24).

### Fixed
- Steam could be left shut down if the Steam setup failed or was cancelled while closing Steam.
- Closing Steam no longer kills unrelated programs with "steam" in their name (e.g. steamcmd,
  SteamTinkerLaunch); only `steam` and `steamwebhelper` are stopped.
- Saving settings or Steam's config no longer replaces a symlinked file with a regular one or
  resets its permissions.
- Steam setup edits only the Proton mapping in `config.vdf`, never a same-numbered block elsewhere.
- An empty `shortcuts.vdf` no longer blocks Steam setup; a stalled protontricks check retries
  instead of aborting.
- The app no longer crashes at startup on an unreadable `settings.json`, or when a Steam or Proton
  folder can't be read; unexpected errors are logged instead of closing the window.
- Applying updates on top of an unfinished install is blocked (it used to delete the install's
  resume point and report success).
- The in-app updater no longer restarts the app in the middle of an install started while it
  was downloading.
- Toggling mods quickly while refreshing could write an incomplete `modlist.txt`.
- The Steam page re-checks requirements after an install instead of showing a stale
  "ModOrganizer.exe not found".
- A half-created MO2 profile (download failed) is repaired on the next "Set active".
- MO2 profile errors stay visible instead of being replaced by the profile count.

## v0.1.9

v0.1.8 was tagged but its release build failed on a CI checksum pin (not an app problem), so it was
never published; everything below ships here.

### Added
- **Engine updated to stalker-gamma-cli 1.40.0** (from 1.3x). What that brings:
  - **Much faster updates.** "Apply updates" only re-extracts the files that changed in the four
    GAMMA git repos instead of expanding all of them every time.
  - **Faster installs and reinstalls**: git repo extraction is multi-threaded.
  - **Resume a failed install or update.** A failed run leaves `resume.txt` in the GAMMA folder;
    the Install and Updates pages show an "Unfinished install/update found" banner with
    **Resume** (skips everything that already completed) and **Discard**.
  - **Correct progress for downloads with no known size.** Addons that used to report absurd
    percentages like 1,000,000% now show the megabytes downloaded, with an indeterminate bar.
  - **Anomaly mirror (experimental).** Tick "Anomaly mirror" on the Install page to fetch a
    repacked, faster-to-extract Anomaly archive first, falling back to ModDB.
  - **Cloudflare workaround (experimental).** Settings → "Cloudflare workaround" takes the address
    of an optional `stalker-gamma-cli-server` (needs Docker) for when ModDB keeps challenging you.
    This replaces the old bundled-Python approach, which no longer exists upstream.
  - Clearer network errors (a hint about DNS, firewall, TLS or QUIC instead of a bare curl code).
- Bundled curl-impersonate is now v2.2.3 and 7-Zip 26.03, matching upstream.

### Changed
- Settings no longer has a "Python API URL" field (the engine no longer uses it; the value is left
  in `settings.json` untouched so the CLI still reads the same file). The unused
  `ExperimentalModDbSettings` block is dropped from `settings.json` the next time you save.
- Nav icons are drawn vector icons that line up and scale, instead of mismatched text glyphs.
- Lists (MO2 profiles, Settings profile list) use the app's dark palette instead of Fluent's grey.
- Steam page is laid out as Requirements / Setup / Steps cards, and runs the requirement check
  automatically when you open it instead of showing an empty Proton picker.
- Empty tables say what they are for instead of showing a blank box.
- The window can be narrower (minimum 640 px) so it tiles cleanly in a tiling window manager.

### Fixed
- Switching the MO2 profile no longer corrupts `ModOrganizer.ini` when a profile name contains
  `$` (it was read as a regex substitution), and it now says so instead of reporting success when
  `ModOrganizer.ini` has no `selected_profile` line.
- "Verify Anomaly" shows progress while it hashes instead of sitting on "Checking…", and a
  truncated `checksums.md5` no longer aborts the whole check.
- Whether curl is required is decided after the active profile's settings are applied, so using the
  Cloudflare workaround server no longer demands libcurl.
- Git extraction rejects tree entries that would write outside the target folder.
- Steam setup hardening:
  - Steam is detected as running even when only the main client is up (updating, or its web
    helper crashed), and setup stops if it will not exit, instead of writing shortcuts that the
    dying client then overwrites.
  - If writing the shortcut fails after Steam was shut down, Steam is started again.
  - A stalled protontricks run is cleaned up and retried like a failed one, and a leftover wine
    process holding the output pipe can no longer hang the step.
  - Component verification matches whole names (`d3dx9` no longer passes on `d3dx9_43`).
  - Launch options single-quote the mount list, so `$`, quotes or backticks in a path stay literal.
  - Existing library artwork for the shortcut is no longer overwritten on a re-run.

## v0.1.7

### Added
- **Ultrawide UI fix.** One button on the Mods page un-stretches the in-game HUD: it switches on
  the widescreen fixes GAMMA already downloads but ships disabled — Dynamic Aspect Ratio Tweaks
  (HUD, 3D PDA, minimap, map markers) plus the 2D scope reticle patch matching your monitor.
  Pick 21:9, 32:9 or 16:10; undo it any time by unticking those mods.
- **Browse buttons on every directory field.** Anomaly, GAMMA and Cache get a native folder
  picker plus an Open button that reveals the folder in your file manager, and the offline
  install's two list files get file pickers.
- **Mod list filter** with "Enable shown" / "Disable shown" for bulk toggling — usable on a
  700-entry list.
- Duplicate an MO2 profile from the MO2 Profiles page.
- The log pane gained Copy, Clear and "Open log file", and now follows new output as it arrives.
- Settings links straight to the config folder and the log file, and flags unsaved edits.

### Fixed
- **The mod list no longer loses MO2's header comment** every time you tick a checkbox. The file
  now round-trips exactly, apart from the entries you actually changed.
- Renaming a profile or editing its paths updates the profile list and the Install page's target
  paths immediately, instead of showing stale values until a restart.
- The Settings page now shows a profile created by a one-click install instead of an empty list.
- Action buttons grey out while an operation is running, rather than failing with a confusing
  "Another operation is running".
- "Run Steam setup" stays disabled until the requirement check passes and the restart is
  acknowledged, and the page says what to press first instead of sitting blank.
- Settings warns about relative paths, which would otherwise scatter a 40 GB install into
  whatever directory the app happened to start from.
- MO2 Profiles keeps your selection after "Set as selected" or "Delete".
- The log file rotates at 8 MB instead of growing without bound across installs.
- The window has a minimum size and button rows wrap instead of clipping when it is narrow.

## v0.1.6

### Fixed
- Steam shortcut setup no longer overwrites your own customizations (play time, custom
  artwork, collection tags) when re-run — only the fields it manages are updated.
- The mod list preserves any non-standard MO2 entries verbatim and in order instead of
  rewriting them.
- Clicking an install button while one is already running no longer wipes the progress table.

### Security
- Build-time downloads (appimagetool, 7-Zip, libcurl-impersonate) are checksum-verified, and
  the CI workflow pins its GitHub Actions to exact commits.
- Archive extraction no longer descends into symlinked directories anywhere in the pipeline.

## v0.1.5

### Security
- **Verified self-updates.** The updater checks the downloaded AppImage against GitHub's
  published SHA-256 and refuses to install a mismatch — no more executing an unverified binary.
- **Safer mod extraction.** Archive permission-normalization no longer follows symlinks, so a
  malicious modpack can't touch files outside the install directory. External tools are invoked
  with properly escaped arguments.
- **Least-privilege CI.** The build workflow's token is read-only except on the release job.

### Fixed
- **Crash-safe writes.** Steam's config.vdf/shortcuts.vdf and settings.json are written
  atomically, so a power loss can't corrupt them and silently drop your Steam shortcuts. A
  truncated shortcuts file is detected instead of quietly rewritten.
- **The app no longer crashes** when a file operation fails (e.g. deleting a mod whose files are
  open in the running game) — it logs the error and carries on.
- **protontricks cleanup** targets the correct Wine prefix (no longer risks killing your other
  Wine apps) and can't hang on a lingering process.
- Fixes for Proton version detection, mount-path matching, and a leaked network client.

## v0.1.4

### Improved
- Operation activity (protontricks components, prefix creation, every setup step) shows live in
  the status bar — no need to open the log pane to see what's happening.

## v0.1.3

### Improved
- Live protontricks feedback: prerequisite installs stream winetricks progress into the log
  pane instead of going silent for minutes.
- Cancelling an operation now reports "cancelled" instead of a misleading FAILED error.

## v0.1.2

### Added
- One-click in-app updates: "Update & restart" downloads the new AppImage, swaps it in place,
  and relaunches.

### Fixed
- Duplicate taskbar icon on KDE: the desktop entry declares `StartupWMClass`, so a pinned
  launcher and the running window group into a single icon.

## v0.1.1

### Fixed
- Steam setup no longer fails at "Restart Steam": the app waits for Steam's full teardown before
  relaunching.

### Added
- Steam library artwork for the GAMMA shortcut: icon, capsules, hero banner, and logo.

## v0.1.0

First release — an all-in-one Linux app to install, update, and play S.T.A.L.K.E.R. G.A.M.M.A.

- One-click install: profile bootstrap, full ~40 GB install, and Steam setup in a single run.
- Steam integration: non-Steam shortcut, newest-Proton auto-select, prefix creation, and
  protontricks prerequisites.
- Self-contained AppImage built by GitHub Actions, with an in-app version check.
