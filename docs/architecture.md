# Architecture

The GUI is an Avalonia 12 app (`src/StalkerGamma.Gui`) on top of the vendored engine
(`src/Stalker.Gamma`, see VENDORED.md). View models never call the engine or the desktop
directly; they go through the shared services below. All services are singletons in the
Microsoft.Extensions.DependencyInjection container built in `App.axaml.cs`.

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

### Steam

`SteamPreflightService` checks Steam, Proton and protontricks for a profile (`CheckAsync`) and
builds the setup context (`ToContext`, `BuildContextForProfileAsync`).
`ShortcutsVdfService.FindForGamma` finds the existing GAMMA shortcut in Steam.

## Area file ownership

Each package changes only its own files. Shared files belong to the foundation.

| Area | Files |
| --- | --- |
| Foundation | `App.axaml(.cs)`, `Program.cs`, `ViewLocator.cs`, `ViewModels/ViewModelBase.cs`, `Styles/**`, `Controls/**`, `Models/CliSettings.cs`, the shared services above, the vendored engine, `Directory.Build.props`, `global.json`, this file |
| Shell | `Views/MainWindow.axaml(.cs)`, `ViewModels/MainViewModel.cs`, `Views/Shell/**`, `Services/Shell/**` |
| Play | `ViewModels/HomeViewModel.cs`, `Views/HomeView.axaml(.cs)`, `Views/Home/**`, `Services/Play/**` |
| Install | `ViewModels/InstallViewModel.cs`, `Views/InstallView.axaml(.cs)`, `Views/Install/**`, `Services/Install/**` |
| Steam | `ViewModels/SteamSetupViewModel.cs`, `Views/SteamSetupView.axaml(.cs)`, `Views/Steam/**`, `Services/Steam/**` |
| Updates | `ViewModels/UpdatesViewModel.cs`, `Views/UpdatesView.axaml(.cs)`, `Views/Updates/**`, `Services/Updates/**`, `Services/GetRemoteGitRepoCommit.cs` |
| Mods and MO2 profiles | `ViewModels/ModsViewModel.cs`, `ViewModels/Mo2ProfilesViewModel.cs`, their views, `Views/Mods/**`, `Services/Mods/**`, `Services/UltrawideFixService.cs`, `Utilities/ModListUtility.cs`, `Utilities/ProfileUtility.cs` |
| Tools | `ViewModels/ToolsViewModel.cs`, `Views/ToolsView.axaml(.cs)`, `Views/Tools/**`, `Services/Maintenance/**`, `Services/AnomalyService.cs` |
| Settings and distribution | `ViewModels/SettingsViewModel.cs`, `Views/SettingsView.axaml(.cs)`, `Views/Settings/**`, `Services/Desktop/**`, `Services/AppUpdateService.cs`, packaging and scripts |

Tests follow the same split: `tests/StalkerGamma.Gui.Tests/<Area>/**` belongs to the area,
`tests/StalkerGamma.Gui.Tests/Foundation/**` to the foundation.

## Registering services

`App.axaml.cs` registers the shared services, then calls one extension method per area, each
in its own file:

| Area | Method | File |
| --- | --- | --- |
| Shell | `AddShellServices` | `Services/Shell/ShellServiceRegistration.cs` |
| Play | `AddPlayServices` | `Services/Play/PlayServiceRegistration.cs` |
| Install | `AddInstallServices` | `Services/Install/InstallServiceRegistration.cs` |
| Steam | `AddSteamServices` | `Services/Steam/SteamServiceRegistration.cs` |
| Updates | `AddUpdatesServices` | `Services/Updates/UpdatesServiceRegistration.cs` |
| Tools | `AddMaintenanceServices` | `Services/Maintenance/MaintenanceServiceRegistration.cs` |
| Mods and MO2 profiles | `AddModsServices` | `Services/Mods/ModsServiceRegistration.cs` |
| Settings and distribution | `AddDesktopServices` | `Services/Desktop/DesktopServiceRegistration.cs` |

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
