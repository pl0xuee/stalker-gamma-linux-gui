# Stalker GAMMA Linux GUI — Design

Date: 2026-07-22 · Status: approved

## Goal

An all-in-one Linux (Arch/CachyOS) desktop app to download, install, update, and play
STALKER G.A.M.M.A.: full installer feature parity with FaithBeam/stalker-gamma-cli, plus
Steam integration (non-Steam shortcut, Proton selection, protontricks prerequisites),
shipped as a single self-contained AppImage.

## Decisions

| Topic | Decision |
|-------|----------|
| Scope | Full CLI feature parity + Steam integration |
| Stack | C# / Avalonia 11, CommunityToolkit.Mvvm, System.Reactive for progress throttling |
| Engine | Vendored `Stalker.Gamma` + `LibCurlImpersonate` sources (GPL-3.0) from upstream commit `3869580` — full ownership, no upstream dependency (see `VENDORED.md`) |
| Config | Shares the CLI's `~/.config/stalker-gamma/settings.json` format, staying CLI-interchangeable |
| Distribution | AppImage only (no AUR); external binaries (7zz, libcurl-impersonate.so, cacert.pem) bundled inside |
| Steam integration | Jackify-style: binary-VDF shortcut in `userdata/<id>/config/shortcuts.vdf` (random negative appid, tagged `StalkerGammaGui`), CompatToolMapping raw-text edit in `config/config.vdf`, both backed up first (newest 5 kept). Prefix via `proton run wineboot -u` + `STEAM_COMPAT_DATA_PATH`. Prerequisites via `protontricks --no-bwrap <appid> -q`, checked afterwards against the prefix's `winetricks.log` |
| Prerequisite verbs | Always: `d3dcompiler_43 d3dcompiler_47 d3dx10 d3dx11_43 d3dx9 vcrun2022`. Extra compatibility components, on by default with an opt-out on the Steam page: `dx8vb quartz` (quartz downloads about 1.4 GB once). No separate `win10` call: Proton prefixes already default to Windows 10. DXVK is left to Proton |
| Steam account | The newest sign-in in `loginusers.vdf` (highest Timestamp), which is the account protontricks reads; the page warns when Steam's MostRecent account differs |
| Proton choice | Newest installed proton-cachyos* → newest GE-Proton* → Valve Proton Experimental → newest numbered Valve Proton, from `compatibilitytools.d`, `STEAM_EXTRA_COMPAT_TOOLS_PATHS` and every Steam library; user-overridable. GE-Proton can be downloaded from the page (sha512-checked) |
| Launch options | `STEAM_COMPAT_MOUNTS` for GAMMA folders outside home (symlinks resolved), optional `PROTON_LOG=1`, `gamemoderun` and `mangohud` when installed, and `moshortcut://:Anomaly (<renderer>)` to skip the Mod Organizer window |
| protontricks | Native, or the Flathub build (`com.github.Matoking.protontricks`, given access to the GAMMA folders with `flatpak override --user --filesystem`) |
| Out of scope | AUR, automated setup for Flatpak or Snap Steam (the page shows the manual steps instead), Windows/macOS, cloudscraper python server |

## Architecture

Single Avalonia window: sidebar (Install · Updates · Mods · MO2 Profiles · Settings ·
Steam Setup), content region, status bar with overall progress + Cancel, collapsible log pane.

- Engine consumed via its DI entry point `RegisterCoreGammaServices()`; each operation runs
  in a fresh DI scope, one at a time (`OperationRunner`), because `StalkerGammaSettings` and
  `GammaProgress` are process-wide singletons.
- Progress: subscribe `IGammaProgress.ProgressChanged` / `DebugProgressChanged`, throttle with
  Rx `.Sample(100ms)`, marshal to `Dispatcher.UIThread`.
- Cancellation: `CancellationTokenSource` per operation, honored down to native curl.
- Errors: engine throws typed exceptions; surfaced in status bar + error dialog with detail.
- CLI-only logic vendored into the GUI: settings/profiles, MO2 modlist/profile utilities,
  check-anomaly verification, binary path fixup, utilities-ready probe.
- Steam services (all GUI-side, new code): SteamLocator, CompatToolCatalog,
  ShortcutsVdfService, ConfigVdfService, SteamProcessService, ProtonPrefixService,
  ProtontricksService, ProtonDownloadService, SteamPreflightService and
  SteamIntegrationService, which runs setup, repair and removal as numbered steps. Steam is
  closed only when the shortcut or its Proton setting changes, and started again detached;
  the prefix and prerequisites are prepared while it starts.

The full implementation plan (API signatures, flow order, verification) lives in the
project plan file and mirrors this design.
