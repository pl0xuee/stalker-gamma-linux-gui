# Stalker GAMMA Linux GUI

An all-in-one Linux desktop app (Avalonia, .NET 10) to download, install, update, and play
[S.T.A.L.K.E.R. G.A.M.M.A.](https://stalker-gamma.com) on Linux — built for Arch/CachyOS.

![The Install page: one-click install with Steam setup and auto-resume, advanced options tucked away, per-mod progress](docs/images/install-page.png)

Features:
- Full install of Anomaly + GAMMA (engine vendored from
  [FaithBeam/stalker-gamma-cli](https://github.com/FaithBeam/stalker-gamma-cli) 1.52.0, see `VENDORED.md`)
- Resume a failed install or update (it also picks up by itself after a dropped connection),
  fast incremental updates, optional Anomaly mirror
- Update check/apply, MO2 mod enable/disable/delete, MO2 profile management
- Config profiles shared with the upstream CLI (`~/.config/stalker-gamma/settings.json`)
- Steam integration: adds a non-Steam shortcut for Mod Organizer 2, auto-selects the newest
  installed Proton-CachyOS/Proton-GE, creates the Proton prefix, and installs prerequisites
  via protontricks
- Ships as a single self-contained AppImage

## Build

Needs the .NET 10 SDK, plus `gcc`, `g++` and `make`: `setup-deps.sh` builds the 7-Zip library
(`7z.so`) from source, since 7-Zip only publishes the `7zz` executable for Linux. At runtime
nothing extra is needed (no `unzip`/`tar`/`7z` on your PATH). For distro packages: without a
bundled `7z.so` the app uses the system's 7-Zip 23 or later (`/usr/lib/7zip/7z.so` and similar),
`STALKER_GAMMA_7Z_PATH` overrides which 7-Zip library is loaded, and without a bundled
`cacert.pem` it uses the system's CA certificates.

```sh
dotnet build                                   # debug build
scripts/setup-deps.sh src/StalkerGamma.Gui/bin/Debug/net10.0   # fetch libcurl-impersonate/cacert, build 7z.so
dotnet run --project src/StalkerGamma.Gui
```

## AppImage

```sh
scripts/build-appimage.sh    # produces StalkerGammaGui-x86_64.AppImage
```

License: GPL-3.0 (see `LICENSE`).
