# Vendored code

`src/Stalker.Gamma/`, `src/LibCurlImpersonate/` and `src/LibSevenZip/` are vendored from
[FaithBeam/stalker-gamma-cli](https://github.com/FaithBeam/stalker-gamma-cli) (GPL-3.0).

- Source commit: `b8d08f11aeb4ad6122e0f2583265e3f880438444` (upstream release tag `1.52.0`, 2026-12-19)
- Vendored on: 2026-12-19. Earlier syncs:
  - `d906988764328e8bbf6baa0db9bc83b7325ac280`, release 1.47.0, 2026-11-28 (vendored 2026-12-01)
  - `3854a9319e88e5419664307415a32854cc98782b`, release 1.40.0, 2026-10-26
  - `3869580b33c6928578c7d512e620f3f54969b085`, 2026-05-22
- Original namespaces and project names are kept so future diffs against upstream stay readable.
- `LibSevenZip` (since 1.47.0) extracts archives in-process through the 7-Zip library (`7z.so`),
  which `scripts/setup-deps.sh` builds from source like upstream's `build/linux/Makefile`. Since
  1.52.0 it also finds a distro's 7-Zip 23+ (`/usr/lib/7zip/7z.so` and similar) when none is
  bundled, and `LibCurlImpersonate` falls back to the system CA bundle when `cacert.pem` is missing.

Local modifications are listed here as they happen:

| File | Change | Reason | Re-checked in the 1.52.0 sync |
|------|--------|--------|-------------------------------|
| (upstream `Directory.Build.props` not copied) | Replaced by this repo's root `Directory.Build.props` (net10.0, Nullable, ImplicitUsings; no `PublishAot`). Upstream's also sets `TreatWarningsAsErrors`; not carried over, the engine builds with zero warnings | GUI app is published self-contained JIT, not AOT | Upstream's props unchanged in 1.47.0..1.52.0; the engine still builds with zero warnings |
| `Utilities/DirUtils.cs` | `NormalizePermissions`, `CountFiles` and `CopyDirectoryInternal` skip directory symlinks (reparse points) | Security: a malicious mod archive could plant a symlink and chmod/copy files outside the install tree | File unchanged upstream; all three skips present. The new `CreateSymbolicLinkUtility` (gamma/downloads re-linking, #68) doesn't call `DirUtils` and moves links as links, so it needs no guard |
| `GammaInstallerServices/GammaProgress.cs` | `Reset()` is public | The GUI is one long-lived process and re-baselines progress between operations; the CLI is one process per command | Upstream only added `GammaProgressType.Archive`; `Reset()` is still public |
| `OpenApi/GithubClient/kiota-lock.json` | `descriptionLocation` scrubbed to `api.github.com.yaml` | Upstream's lock file contains the author's local filesystem path | File unchanged upstream; scrub still applied |
| `Services/GitService.cs` | `ExtractBlobs` rejects tree entries that resolve outside the output directory | Security: blobs are written straight from the object database, bypassing libgit2's checkout path validation | Upstream added `ReadRootFile`, which only reads a root blob's text and writes nothing; the guard in `ExtractBlobs` is intact |

After applying the upstream diff, `diff -r` of `src/` against a `git archive` of the tag shows only
the rows above.

Dropped in the 1.47.0 sync:

- `Utilities/RunProcessUtility.cs` (`ProcessStartInfo.ArgumentList` instead of hand-quoted
  `Arguments`): upstream deleted the file. Archives are now extracted in-process by `LibSevenZip`,
  which itself rejects entries that would land outside the destination, so no archive or
  destination path reaches a command line any more. The only remaining child process
  (`PowerShellCmd`, Windows-only) passes a base64 `-EncodedCommand`.

## CLI to GUI parity map

Only the engine projects are vendored; the CLI project itself is not. The GUI re-implements the
CLI's command logic on top of the engine, so every upstream command and option is listed here with
where the GUI does the same thing, or why it doesn't.

| Upstream command / option | GUI location |
|---------------------------|--------------|
| `full-install` | `GammaOperations.FullInstallAsync`, Install page (`InstallViewModel`) and Tools page "Repair GAMMA" |
| `full-install --offline-archive-path` | Install page, advanced: Install source "Offline archive" (`Services/Install/OfflineArchiveService.cs`, port of `Utilities/OfflineArchiveUtility.cs`) |
| `full-install --mod-pack-maker-path`, `--mod-list-path` | Install page, advanced: offline mod list files |
| `full-install --minimal`, `--skip-github-downloads`, `--skip-extract-on-hash-match` | Install page, advanced options (`InstallRunOptions`) |
| `full-install`/`update apply --preserve-user-settings`, `--preserve-mcm-settings` | Install and Updates page checkboxes (`InstallRunOptions`, `UpdateRunOptions`) |
| `full-install`/`anomaly install --use-anomaly-mirror` | Install page, advanced checkbox |
| `full-install`/`update apply --use-git-repo-mirror` | Install and Updates page "GAMMA repo mirror" checkbox (`InstallRunOptions.UseGitRepoMirror`, `UpdateRunOptions.UseGitRepoMirror`), passed through `OperationRunner` to `SettingsService.ApplyActiveProfileToEngine` |
| `full-install`/`update apply --download-threads` | Profile `DownloadThreads` on the Settings page, overridable per run (`InstallRunOptions.DownloadThreads`, `UpdateRunOptions.DownloadThreads`), clamped to 1..20 like the CLI's `[Range]` (`CliProfile.ClampDownloadThreads`) |
| `full-install`/`update apply --resume` | `ResumeService` plus the Resume buttons on Install and Updates; also automatic after a dropped connection (`NetworkErrors`) |
| `full-install`/`update apply --stalker-gamma-server-url` | Settings > Network, `GuiSettings.StalkerGammaServerUrl` |
| `full-install`/`update apply`/`anomaly install --cf-cookie`, `--user-agent` (and `STALKER_GAMMA_CF_COOKIE`, `STALKER_GAMMA_USER_AGENT`) | Settings > Network, `GuiSettings.ModDbCookie`/`ModDbUserAgent` in `gui-settings.json` (mode 0600), applied as `StalkerGammaSettings.ModDbBrowserSession` |
| `full-install`/`update apply --verbose` | Not needed: the log pane and log file always get every engine message |
| `--json` (every command) | Not needed: the GUI consumes engine events directly |
| `--add-folders-to-win-defender-exclusion`, `--enable-long-paths` | Not implemented (Windows only) |
| `update check` | Updates page (`UpdatesViewModel`), background checks (`Services/Updates/UpdateCheckService.cs`, `BackgroundUpdateChecker.cs`) |
| `update apply` | `GammaOperations.ApplyUpdatesAsync`, Updates page (`UpdatesViewModel`, `Services/Updates/UpdateApplier.cs`). Must call `.WithSkipInstalledModOrganizer()` like upstream `Update.cs` (#76) |
| `anomaly install` | `GammaOperations.InstallAnomalyAsync`, Install page and Tools page "Reinstall Anomaly" |
| `anomaly check` | Tools page "Verify Anomaly", `AnomalyService.CheckAsync` |
| `anomaly purge-shader-cache`, `anomaly delete-reshade` | Tools page, `AnomalyService.PurgeShaderCache`, `AnomalyService.DeleteReshade` |
| `cache prune check`, `cache prune apply` | Tools page, `Services/Maintenance/CachePruneService.cs` |
| `cache backup --output` | Tools page "Create offline archive", `Services/Maintenance/OfflineBackupService.cs` |
| `config create`, `list`, `use`, `delete`, `set`, `info`, `config` (show active) | Settings page (`SettingsViewModel`), same `settings.json` |
| `mo2 config get selected-profile`, `mo2 config set selected-profile`, `mo2 profiles list`, `mo2 profile delete` | MO2 Profiles page (`Mo2ProfilesViewModel`, `Mo2ProfileService`) |
| `mo2 profile list mods`, `mo2 mod status`, `mo2 mod enable`, `mo2 mod disable` | Mods page (`ModsViewModel`) |
| `mo2 mod delete` | Mods page "Remove from profile" (removes the modlist entry, like the CLI); "Delete files from disk" is GUI-only |
| `debug logs` | Log pane "Open log file", Settings page log and config folder buttons |
| `debug hash-install` | Not implemented (zips SHA-256 hashes of the Anomaly, GAMMA and cache folders for upstream bug reports) |
| `gog fix-install` | Not implemented (repairs `ModOrganizer.ini` paths written by the Windows GOG installer) |
| `STALKER_GAMMA_APPDATA` | Config folder override (`AppPaths.ConfigDirVariable`) |
| `STALKER_GAMMA_7Z_PATH`, `STALKER_GAMMA_CURL_DNS_SERVERS` | `Services/SetupUtilitiesService.cs`, as in the CLI |

CLI-side helpers ported into the GUI: `FullInstallCmd`, `UpdateCmds`, `AnomalyInstallCmd`,
`InstallCommandSupport`, `ResumeUtility`, `SetupUtilitiesService`, `UtilitiesReady`.
`scripts/setup-deps.sh` pins the same curl-impersonate / 7-Zip versions as upstream's
`build/linux/Makefile` (the Makefile pins no hashes, so ours come from GitHub's published asset
digests).

## Vendored tests

`tests/Stalker.Gamma.Tests/` and `tests/LibSevenZip.Tests/` are upstream's engine tests from the
same release, built and run with the rest of the solution. Two local changes:

- `tests/Stalker.Gamma.Tests/TempDir.cs` creates its folders under the test output folder instead
  of the system temp folder: the Anomaly installer tests need about 10 GB free, which a RAM-backed
  `/tmp` often lacks.
- `tests/Stalker.Gamma.Tests/LocalPatchRegressionTests.cs` is ours. It covers the security patches
  in the table above (symlinked folders in `DirUtils`, the `ExtractBlobs` path guard), so a re-sync
  that drops one fails the build's tests.

## Re-syncing with upstream

In a clone of upstream:

1. `git diff <old> <new> -- Stalker.Gamma LibCurlImpersonate LibSevenZip > engine.patch` and apply
   it with `git apply --directory=src engine.patch`. Resolve rejects by hand.
2. `diff -r` `src/` against `git archive <new>` of those three folders: the only differences must
   be the local modifications above. Re-check each one and update the table.
3. `git diff <old> <new> -- stalker-gamma-cli/` and walk it against the parity map: every changed
   command, option or helper either changes the GUI location listed, or gets a new row.
4. `git diff <old> <new> -- build/linux/Makefile` for curl-impersonate and 7-Zip version bumps;
   update `scripts/setup-deps.sh` and verify the new SHA-256 against GitHub's asset digest.
5. Copy upstream's test projects over `tests/Stalker.Gamma.Tests` and `tests/LibSevenZip.Tests`,
   keeping the two local changes listed under Vendored tests.
6. Update the source commit above and the engine version in the README.
7. `dotnet test StalkerGamma.Gui.slnx`: the engine, 7-Zip and GUI tests must all pass.
