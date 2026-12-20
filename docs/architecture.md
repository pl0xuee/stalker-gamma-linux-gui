# Architecture

The GUI is an Avalonia 12 app (`src/StalkerGamma.Gui`) on top of the vendored engine
(`src/Stalker.Gamma`, see VENDORED.md). View models never call the engine or the desktop
directly; they go through the shared services below. All services are singletons in the
Microsoft.Extensions.DependencyInjection container built in `App.axaml.cs`; tests reach the
same container through `App.Services`.

## Shared services

These are the seams every page builds on. Their names and signatures are frozen: add to them
only through the foundation, never from a page package.

### Settings and paths

| Type | What it does |
| --- | --- |
| `AppPaths` | Absolute paths: `ConfigDir` (`~/.config/stalker-gamma`), `SettingsPath`, `GuiSettingsPath`, the log. |
| `SettingsService` | Owns the CLI-compatible `settings.json` (`Settings`, `ActiveProfile`, `LoadStatus`, `IsReadOnly`, `SaveAsync`, `Reload`, `SetActive`, `CreateDefaultProfile`, `ReplaceProfile`, events `ActiveProfileChanged` and `Saved`). `ApplyActiveProfileToEngine` copies the active profile into the engine before a run. |
| `GuiSettingsService` | GUI-only settings in `gui-settings.json` (mode 0600): download server, ModDB session, update checks, window and pane layout, backups, last run options, per-profile Steam choices. |
| `GammaLayout` | Paths inside a GAMMA folder: `Mo2Exe`, `ModsDir`, `ProfilesDir`, `DownloadsDir`, `ModListPath` and so on. |
| `Strings` | Player-facing text used in more than one place (`NoActiveProfile`, `FinishRunningOperation`, `SeeLogForDetails`, `SettingsReadOnly`). |
| `EngineInfo` | `Version` and `Commit` of the vendored engine. |

### Running operations

| Type | What it does |
| --- | --- |
| `OperationRunner` | Runs one operation at a time: `RunAsync(name, work, kind, downloadThreadsOverride, usesEngine, quiet, useAnomalyMirror, useGitRepoMirror)` returns an `OperationResult(Outcome, Error, Friendly)`. `IsBusy`, `CurrentOperation`, `CurrentKind`, `Cancel()`, `WhenIdle()`, events `Started` and `Completed`. `usesEngine: false` skips the engine setup and the 7-Zip check. A `quiet` run raises no events and is cancelled when a normal run starts. |
| `GammaOperations` | The engine calls: `FullInstallAsync`, `ApplyUpdatesAsync`, `InstallAnomalyAsync`. Handles resume files, automatic retries after dropped connections (30, 60 and 120 s) and saves the run options next to the resume file. |
| `ProgressTracker` | All progress of the running operation: `Rows` (`ModProgressRow` with `State` and `Error`), `OverallFraction`, `Completed`/`Total`, `BytesDone`/`BytesTotal`, `BytesPerSecond`, `Eta`, `Stage`, `CurrentItem`, `IsActive`, `Kind`. Fed by the engine, or by `SetStage`, `ReportRow` and `ReportOverall` for work the app does itself. Resets when a normal run starts. |
| `ResumeService` | `resume.txt` (`Find`, `LoadAsync`, `Write`, `Delete`) and the `.gui-resume.json` sidecar (`LoadRunOptions`, `WriteRunOptions`, `MarkOneClick`, `IsOneClick`, `ClearOneClick`). |
| `FailureAdvisor` | `Describe(Exception)` turns any failure into a `UserFacingError(Kind, Title, Message, Detail, HelpUrl, CanResume)` for the page to show. |
| `IUtilitiesReady` | Whether the native 7-Zip library loads; checked before every engine run. |

### Shell seams

| Type | What it does |
| --- | --- |
| `IDialogService` | `ConfirmAsync`, `ChooseAsync`, `PickFolderAsync`, `PickFileAsync`, `PickSaveFileAsync`, `Reveal`, `OpenUrl`, `CopyTextAsync`. The app uses `AvaloniaDialogService`; tests use a fake. |
| `NavigationService` | `Navigate(PageKey, section)` and `NavigateAsync`, `Current`, `CurrentSection`, event `Navigated`. `MainViewModel` is the host. |
| `IPageViewModel` | Implemented by page view models: `OnNavigatedToAsync(section)` refreshes the page when it's shown; `ConfirmLeaveAsync()` can keep the player on the page. |
| `AppAlertsService` | App-wide banners above the page: `Set(AppAlert)` (replaces by `Id`), `Remove(id)`, `Alerts`. |
| `IStartupTask` | Background work started once the main window is open; cancelled when the app closes. |

### Machine state

| Type | What it does |
| --- | --- |
| `InstallStateService` | `Current` and `Get(profile)` give an `InstallState`: profile present, GAMMA and Anomaly installed, installed GAMMA commit and date, resumable run. Refreshes after every operation and when the active profile changes. |
| `UpdateStatusService` | Last GAMMA and app update check results, persisted in `gui-settings.json`. Pages report into it with the `Report*` methods. |
| `GameProcessService` | Polls `/proc` every 3 s: `IsMo2Running`, `IsGameRunning`, `IsAnyRunning`, event `Changed`. |
| `DiskInfoService` | `GetFreeBytes`, `GetMount`, `GetDirectorySizeAsync` (cached for 10 minutes), `FormatBytes`. |
| `IBackupService` | Backups of a profile's player data. Implemented by the Tools package in `Services/Maintenance/BackupService.cs`. |

### Pages and the shell

| Type | What it does |
| --- | --- |
| `PageKey` | `Home`, `Install`, `Steam`, `Updates`, `Mods`, `Mo2Profiles`, `Tools`, `Settings`: one per rail entry, in rail order. |
| `NavItem` | A rail entry (in `ViewModels/MainViewModel.cs`): `Name`, `Key`, `Page`, `Hint`, `LockDuringRun`, `Geometry` (from the `Icon.*` resource it was given) and an observable `BadgeText` (`HasBadge`). |
| `MainViewModel` | The navigation host. `NavItems`, `SelectedNavItem`, `CurrentNavItem`, `IsPageLocked`, `Alerts` (the `AppAlertsService` list as Callouts). Starts on PLAY when GAMMA is installed, otherwise on Install. |
| `PageTemplate` | `Controls/PageTemplate.cs`. Wraps a page's `DataTemplate` in `App.axaml` and builds its view once per view model, so a page keeps its scroll and expander state. A view still shown elsewhere gets a fresh copy. |

Rail order, icons and hints:

| Page | Icon | Hint | Locked while a run is in progress |
| --- | --- | --- | --- |
| PLAY | `Icon.Play` | Launch & status | no |
| INSTALL | `Icon.Download` | Install or resume | no |
| STEAM | `Icon.Steam` | Add to Steam & Proton | no |
| UPDATES | `Icon.Refresh` | Get the latest GAMMA | no |
| MODS | `Icon.Mods` | Turn mods on or off | yes |
| MO2 PROFILES | `Icon.Profiles` | Mod Organizer profiles | yes |
| TOOLS | `Icon.Wrench` | Verify, back up, clean up | no |
| SETTINGS | `Icon.Settings` | Folders & app | yes |

A new page needs a `PageKey`, a `NavItem` in `MainViewModel`, a view model implementing
`IPageViewModel`, and a `PageTemplate` entry in `App.axaml` (all foundation or shell files).

### Steam

`SteamPreflightService` checks Steam, Proton and protontricks for a profile (`CheckAsync`) and
builds the setup context (`ToContext`, `BuildContextForProfileAsync`).
`ShortcutsVdfService.FindForGamma` finds the existing GAMMA shortcut in Steam.

## Area file ownership

Each package changes only its own files. Shared files belong to the foundation.

| Area | Files |
| --- | --- |
| Foundation | `App.axaml(.cs)`, `Program.cs`, `ViewModels/ViewModelBase.cs`, `Styles/**`, `Controls/**`, `Models/**`, `Utilities/ModOrganizerIni.cs`, `Utilities/GammaLayout.cs`, the shared services above, the vendored engine, `Directory.Build.props`, `global.json`, this file |
| Shell | `Views/MainWindow.axaml(.cs)`, `ViewModels/MainViewModel.cs`, `Views/Shell/**`, `Services/Shell/**` |
| Play | `ViewModels/HomeViewModel.cs`, `Views/HomeView.axaml(.cs)`, `Views/Home/**`, `Services/Play/**` |
| Install | `ViewModels/InstallViewModel.cs`, `Views/InstallView.axaml(.cs)`, `Views/Install/**`, `Services/Install/**` |
| Steam | `ViewModels/SteamSetupViewModel.cs`, `Views/SteamSetupView.axaml(.cs)`, `Views/Steam/**`, `Services/Steam/**` |
| Updates | `ViewModels/UpdatesViewModel.cs`, `Views/UpdatesView.axaml(.cs)`, `Views/Updates/**`, `Services/Updates/**`, `Services/GetRemoteGitRepoCommit.cs` |
| Mods and MO2 profiles | `ViewModels/ModsViewModel.cs`, `ViewModels/Mo2ProfilesViewModel.cs`, their views, `Views/Mods/**`, `Services/Mods/**`, `Services/UltrawideFixService.cs`, `Utilities/ModListUtility.cs`, `Utilities/ProfileUtility.cs` |
| Tools | `ViewModels/ToolsViewModel.cs`, `Views/ToolsView.axaml(.cs)`, `Views/Tools/**`, `Services/Maintenance/**`, `Services/AnomalyService.cs` |
| Settings and distribution | `ViewModels/SettingsViewModel.cs`, `Views/SettingsView.axaml(.cs)`, `Views/Settings/**`, `Services/Desktop/**`, `Services/AppUpdateService.cs`, packaging and scripts |

Each area's `Services/<Area>/<Area>ServiceRegistration.cs` belongs to that area, even though
the foundation created it.

Tests follow the same split: `tests/StalkerGamma.Gui.Tests/<Area>/**` belongs to the area,
`tests/StalkerGamma.Gui.Tests/Foundation/**` and `Smoke/**` to the foundation.

## Pages as the foundation left them

The PLAY and Tools pages start as small working pages: a `PageHeader` and an `EmptyState` that
follows the install state (nothing installed, an unfinished install or update, installed) and
sends the player to the page that helps. `HomeViewModel.Classify(InstallState, pendingCommand)`
is the pure state choice. `Services/Updates/BackgroundUpdateChecker` is registered as an
`IStartupTask` and doesn't check anything yet. `Services/Maintenance/BackupService` throws
`NotSupportedException`. Their areas replace all of these.

## Smoke tests

`tests/StalkerGamma.Gui.Tests/Smoke` opens the real `MainWindow` on the shared headless app and
checks what a player sees, so they hold however the shell and pages change inside:

- every `PageKey` navigates and shows a `UserControl` named after its view model (`XViewModel`
  shows `XView`), never the type-name fallback;
- the rail lists the eight pages once, in the order above, each with an icon and a hint;
- returning to a page shows the same view instance;
- with no active profile, the Install page shows text that mentions the profile;
- while a run is in progress Mods, MO2 Profiles and Settings are disabled and Install and PLAY
  are not, and Mods is usable again once the run ends.

They rely on `MainWindow` taking `MainViewModel` as its `DataContext`, on
`MainViewModel.NavItems` (`Key`, `Page`, `Geometry`, `Hint`), and on `NavigationService`. Keep
those working, or change the smoke tests in the same commit.

## Registering services

`App.axaml.cs` registers the shared services, then calls one extension method per area, each
in its own file:

| Area | Method | File |
| --- | --- | --- |
| Area | Method | File | Registers today |
| --- | --- | --- | --- |
| Shell | `AddShellServices` | `Services/Shell/ShellServiceRegistration.cs` | `MainViewModel` |
| Play | `AddPlayServices` | `Services/Play/PlayServiceRegistration.cs` | `HomeViewModel` |
| Install | `AddInstallServices` | `Services/Install/InstallServiceRegistration.cs` | `InstallViewModel` |
| Steam | `AddSteamServices` | `Services/Steam/SteamServiceRegistration.cs` | `SteamLocator`, `CompatToolCatalog`, `ShortcutsVdfService`, `ConfigVdfService`, `SteamProcessService`, `ProtonPrefixService`, `ProtontricksService`, `SteamGridArtService`, `SteamIntegrationService`, `SteamPreflightService`, `SteamSetupViewModel` |
| Updates | `AddUpdatesServices` | `Services/Updates/UpdatesServiceRegistration.cs` | `GetRemoteGitRepoCommit`, `UpdatesViewModel`, `BackgroundUpdateChecker` (also as `IStartupTask`) |
| Tools | `AddMaintenanceServices` | `Services/Maintenance/MaintenanceServiceRegistration.cs` | `AnomalyService`, `IBackupService` as `BackupService`, `ToolsViewModel` |
| Mods and MO2 profiles | `AddModsServices` | `Services/Mods/ModsServiceRegistration.cs` | `UltrawideFixService`, `ModsViewModel`, `Mo2ProfilesViewModel` |
| Settings and distribution | `AddDesktopServices` | `Services/Desktop/DesktopServiceRegistration.cs` | `AppUpdateService`, `SettingsViewModel` |

Each method lives in a static class named after its file, in the folder's namespace
(`StalkerGamma.Gui.Services.<Area>`).

A package registers its new services only in its own file, as singletons:

```csharp
public static IServiceCollection AddUpdatesServices(this IServiceCollection services) =>
    services
        .AddSingleton<UpdatesViewModel>()
        .AddSingleton<BackgroundUpdateChecker>()
        .AddSingleton<IStartupTask>(sp => sp.GetRequiredService<BackgroundUpdateChecker>());
```

Background work implements `IStartupTask`. Register it as above, forwarding the singleton so
that pages and the startup runner share one instance. The app starts every `IStartupTask`
once the main window is open, each on its own task; a failure is logged and doesn't stop the
others.

## Conventions

- Long-running work goes through `OperationRunner.RunAsync`, so only one operation runs at a
  time, the shell can lock pages and the log gets the failure detail. Show
  `OperationResult.Friendly` on the page, never the raw exception.
- Ask the player and open files, folders and links through `IDialogService`, not Avalonia
  APIs, so view models stay testable.
- Raise app-wide problems with `AppAlertsService`; keep problems that belong to one page on
  that page.
- Change pages with `NavigationService.Navigate`, not by setting the shell's selection.
- Read and write `settings.json` only through `SettingsService`. It stays readable by the
  stalker-gamma CLI.
