# Vendored code

`src/Stalker.Gamma/`, `src/LibCurlImpersonate/` and `src/LibSevenZip/` are vendored from
[FaithBeam/stalker-gamma-cli](https://github.com/FaithBeam/stalker-gamma-cli) (GPL-3.0).

- Source commit: `d906988764328e8bbf6baa0db9bc83b7325ac280` (upstream release tag `1.47.0`, 2026-11-28)
- Vendored on: 2026-12-01 (previously `3854a9319e88e5419664307415a32854cc98782b`, release 1.40.0, 2026-10-26;
  before that `3869580b33c6928578c7d512e620f3f54969b085`, 2026-05-22)
- Original namespaces and project names are kept so future diffs against upstream stay readable.
- `LibSevenZip` is new in this sync: upstream replaced the `7zz`/`unzip`/`tar` child processes with
  in-process extraction through the 7-Zip library (`7z.so`), which `scripts/setup-deps.sh` builds
  from source like upstream's `build/linux/Makefile`.

Local modifications are listed here as they happen:

| File | Change | Reason |
|------|--------|--------|
| (upstream `Directory.Build.props` not copied) | Replaced by this repo's root `Directory.Build.props` (net10.0, Nullable, ImplicitUsings; no `PublishAot`). Upstream's also sets `TreatWarningsAsErrors` (moved there from `Stalker.Gamma.csproj` in 1.4x); not carried over, the engine currently builds with zero warnings | GUI app is published self-contained JIT, not AOT |
| `Utilities/DirUtils.cs` | `NormalizePermissions`, `CountFiles` and `CopyDirectoryInternal` skip directory symlinks (reparse points) | Security: a malicious mod archive could plant a symlink and chmod/copy files outside the install tree |
| `GammaInstallerServices/GammaProgress.cs` | `Reset()` is public | The GUI is one long-lived process and re-baselines progress between operations; the CLI is one process per command |
| `OpenApi/GithubClient/kiota-lock.json` | `descriptionLocation` scrubbed to `api.github.com.yaml` | Upstream's lock file contains the author's local filesystem path |
| `Services/GitService.cs` | `ExtractBlobs` rejects tree entries that resolve outside the output directory | Security: blobs are written straight from the object database, bypassing libgit2's checkout path validation |

Dropped in the 1.47.0 sync:

- `Utilities/RunProcessUtility.cs` (`ProcessStartInfo.ArgumentList` instead of hand-quoted
  `Arguments`): upstream deleted the file. Archives are now extracted in-process by `LibSevenZip`,
  which itself rejects entries that would land outside the destination, so no archive or
  destination path reaches a command line any more. The only remaining child process
  (`PowerShellCmd`, Windows-only) passes a base64 `-EncodedCommand`.

Only the engine projects are vendored; the CLI project itself is not.
The GUI re-implements the CLI's command logic (`FullInstallCmd`, `UpdateCmds`, `AnomalyInstallCmd`,
`InstallCommandSupport`, `ResumeUtility`, `SetupUtilitiesService`, `UtilitiesReady`) on top of the
engine, so after a re-sync check those files in upstream's `stalker-gamma-cli/` for behavioural
changes too. `scripts/setup-deps.sh` pins the same curl-impersonate / 7-Zip versions as upstream's
`build/linux/Makefile`.

To re-sync with upstream: in a clone of upstream, `git diff <old> <new> -- Stalker.Gamma
LibCurlImpersonate LibSevenZip`, apply it onto `src/`, resolve rejects by hand, re-check every
local modification above, and update the commit hash.
