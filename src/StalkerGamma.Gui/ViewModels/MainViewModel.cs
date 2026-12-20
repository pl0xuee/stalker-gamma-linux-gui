using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Stalker.Gamma.GammaInstallerServices;
using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Shell;

namespace StalkerGamma.Gui.ViewModels;

/// <summary>An entry in the rail.</summary>
/// <param name="icon">Key of the icon resource, e.g. "Icon.Play".</param>
/// <param name="lockDuringRun">
/// Page edits files the engine is using (settings, modlist.txt, MO2 profiles), so it's greyed
/// out while an operation runs.
/// </param>
public sealed partial class NavItem(
    string name,
    string icon,
    PageKey key,
    ViewModelBase page,
    string hint,
    bool lockDuringRun = false
) : ObservableObject
{
    public string Name { get; } = name;
    public PageKey Key { get; } = key;
    public ViewModelBase Page { get; } = page;
    public string Hint { get; } = hint;
    public bool LockDuringRun { get; } = lockDuringRun;

    public Geometry? Geometry { get; } =
        Application.Current?.TryGetResource(icon, null, out var value) == true ? value as Geometry : null;

    /// <summary>Short count shown on the item (pending updates, say); null or empty hides it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge))]
    public partial string? BadgeText { get; set; }

    public bool HasBadge => !string.IsNullOrEmpty(BadgeText);

    /// <summary>The tooltip in the narrow rail, where only the icon shows; says what the badge counts.</summary>
    [ObservableProperty]
    public partial string Tip { get; set; } = name;
}

/// <summary>A button on an alert banner.</summary>
public sealed record AlertActionItem(string Label, IRelayCommand Command, bool Primary);

/// <summary>An <see cref="AppAlert"/> ready for the shell's banner list.</summary>
public sealed record AlertItem(
    AlertSeverity Severity,
    string Title,
    string Message,
    IReadOnlyList<AlertActionItem> Actions,
    bool Dismissible,
    IRelayCommand Dismiss
);

public partial class MainViewModel : ViewModelBase
{
    public const string DependencyAlertId = "missing-dependency";
    public const string SettingsAlertId = "settings-file";
    public const string GameRunningAlertId = "game-running";
    public const string AppUpdateAlertId = "app-update";

    /// <summary>The Settings section that holds the app version and self-update.</summary>
    public const string ApplicationSection = "application";

    public ObservableCollection<NavItem> NavItems { get; }

    /// <summary>App-wide banners shown above every page.</summary>
    public ObservableCollection<AlertItem> Alerts { get; } = [];

    /// <summary>The activity log pane.</summary>
    public ActivityLog Log { get; }

    /// <summary>Decides whether the window may close while something runs.</summary>
    public CloseGuard CloseGuard { get; }

    /// <summary>The rail's highlighted entry; changing it asks to move to that page.</summary>
    [ObservableProperty]
    public partial NavItem? SelectedNavItem { get; set; }

    /// <summary>The page shown, which lags <see cref="SelectedNavItem"/> while leaving is confirmed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPageLocked), nameof(ShowStatusProgress))]
    public partial NavItem? CurrentNavItem { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPageLocked), nameof(ShowStatusProgress))]
    public partial bool IsBusy { get; set; }

    public bool IsPageLocked => IsBusy && CurrentNavItem?.LockDuringRun == true;

    /// <summary>Why the page is locked, worded for what's running.</summary>
    [ObservableProperty]
    public partial string LockMessage { get; private set; } = ShellText.LockMessage(null);

    /// <summary>One line in the status bar: what's happening, or how the last run ended.</summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = ShellText.Ready;

    /// <summary>The glyph before <see cref="StatusText"/>; null shows none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusIcon))]
    public partial StatusState? StatusState { get; private set; }

    public bool HasStatusIcon => StatusState is not null;

    [ObservableProperty]
    public partial double OverallProgress { get; private set; }

    /// <summary>The share done isn't known yet (a step that reports no progress).</summary>
    [ObservableProperty]
    public partial bool IsProgressIndeterminate { get; private set; }

    /// <summary>"42%", or empty while the share done isn't known.</summary>
    [ObservableProperty]
    public partial string ProgressPercent { get; private set; } = "";

    /// <summary>
    /// The status bar's own progress, hidden when the page shown already has a progress panel
    /// for this run.
    /// </summary>
    public bool ShowStatusProgress => IsBusy && !ShellText.PageShowsProgress(CurrentNavItem?.Key, _runningKind);

    [ObservableProperty]
    public partial string WindowTitle { get; private set; } = ShellText.AppTitle;

    /// <summary>"v0.2.0" in the rail footer.</summary>
    public string VersionText { get; } = ShellText.Version(AppUpdateService.CurrentVersion);

    [ObservableProperty]
    public partial bool HasAppUpdate { get; private set; }

    [ObservableProperty]
    public partial string VersionTip { get; private set; } = "About this app and its updates";

    public MainViewModel(
        HomeViewModel home,
        InstallViewModel install,
        UpdatesViewModel updates,
        ModsViewModel mods,
        Mo2ProfilesViewModel profiles,
        SettingsViewModel settings,
        SteamSetupViewModel steamSetup,
        ToolsViewModel tools,
        OperationRunner runner,
        IUtilitiesReady utilitiesReady,
        LogService log,
        GammaProgress gammaProgress,
        NavigationService navigation,
        AppAlertsService alerts,
        SettingsService settingsService,
        IDialogService dialogs,
        ProgressTracker progress,
        GameProcessService gameProcess,
        UpdateStatusService updateStatus,
        GuiSettingsService guiSettings,
        ActivityLog activityLog,
        CloseGuard closeGuard,
        NotificationService notifications,
        InstallStateService installState
    )
    {
        _runner = runner;
        _log = log;
        _navigation = navigation;
        _alerts = alerts;
        _dialogs = dialogs;
        _progress = progress;
        _gameProcess = gameProcess;
        _updateStatus = updateStatus;
        _guiSettings = guiSettings;
        _notifications = notifications;
        Log = activityLog;
        CloseGuard = closeGuard;
        NavItems =
        [
            // Ordered by a player's journey: play, or install first, then Steam, then keeping
            // the install up to date and tinkering with it.
            new NavItem("PLAY", "Icon.Play", PageKey.Home, home, "Launch & status"),
            new NavItem("INSTALL", "Icon.Download", PageKey.Install, install, "Install or resume"),
            new NavItem("STEAM", "Icon.Steam", PageKey.Steam, steamSetup, "Add to Steam & Proton"),
            new NavItem("UPDATES", "Icon.Refresh", PageKey.Updates, updates, "Get the latest GAMMA"),
            new NavItem("MODS", "Icon.Mods", PageKey.Mods, mods, "Turn mods on or off", lockDuringRun: true),
            new NavItem(
                "MO2 PROFILES",
                "Icon.Profiles",
                PageKey.Mo2Profiles,
                profiles,
                "Mod Organizer profiles",
                lockDuringRun: true
            ),
            new NavItem("TOOLS", "Icon.Wrench", PageKey.Tools, tools, "Verify, back up, clean up"),
            new NavItem("SETTINGS", "Icon.Settings", PageKey.Settings, settings, "Folders & app", lockDuringRun: true),
        ];
        _updatesItem = NavItems.Single(n => n.Key == PageKey.Updates);
        navigation.SetHost(ShowPageAsync);
        alerts.Alerts.CollectionChanged += (_, _) => SyncAlerts();

        // Mirror activity into the status bar during an operation so steps that report no
        // engine progress (protontricks, prefix creation) aren't silent with the log closed.
        log.LineAdded += line =>
            Dispatcher.UIThread.Post(() =>
            {
                // The runner's own "<name>: started" line says less than the "<name>…" already shown.
                var message = LogLineClassifier.Parse(line).Message;
                if (IsBusy && message != $"{_runningName}: started")
                {
                    StatusText = ShellText.FirstLine(message);
                }
            });
        activityLog.Feedback += message =>
        {
            if (!IsBusy)
            {
                StatusText = message;
                StatusState = Controls.StatusState.Ok;
            }
        };

        runner.Started += name =>
        {
            var kind = runner.CurrentKind;
            Dispatcher.UIThread.Post(() => OnRunStarted(name, kind));
        };
        runner.Completed += (name, result) => Dispatcher.UIThread.Post(() => OnRunCompleted(name, result));
        progress.PropertyChanged += OnProgressChanged;

        Observable
            .FromEventPattern<GammaProgress.GammaInstallWarningEventArgs>(
                h => gammaProgress.Warning += h,
                h => gammaProgress.Warning -= h
            )
            .Select(x => x.EventArgs)
            .Subscribe(e => log.Append($"Warning: {e.Message}"));

        var (ready, reason) = utilitiesReady.Check();
        if (!ready)
        {
            StatusText = "A required component is missing";
            StatusState = Controls.StatusState.Failed;
            log.Append($"Dependency check failed:\n{reason}");
            ShowDependencyAlert(reason);
        }
        ShowSettingsAlert(settingsService);

        gameProcess.Changed += SyncGameRunningAlert;
        SyncGameRunningAlert();
        updateStatus.PropertyChanged += OnUpdateStatusChanged;
        SyncUpdateStatus();

        // Once GAMMA is in place the player comes back to play it; before that, to install it.
        _ = navigation.NavigateAsync(installState.Current.GammaInstalled ? PageKey.Home : PageKey.Install);
    }

    /// <summary>The window's last size and position, to restore.</summary>
    public WindowPlacement SavedWindow => _guiSettings.Current.Window;

    /// <summary>The log pane's last height.</summary>
    public double SavedLogPaneHeight => _guiSettings.Current.LogPaneHeight;

    /// <summary>The window's focus, so finished runs notify only a player who's elsewhere.</summary>
    public void SetWindowActive(bool active) => _notifications.IsWindowActive = active;

    /// <summary>True when the window may close (see <see cref="Services.Shell.CloseGuard"/>).</summary>
    public Task<bool> ConfirmCloseAsync(CloseGuard? guard = null) =>
        (guard ?? CloseGuard).ConfirmCloseAsync(CurrentNavItem?.Page as IPageViewModel);

    /// <summary>Remembers the window and log pane layout for the next start.</summary>
    public async Task SaveLayoutAsync(WindowPlacement? window, double? logPaneHeight)
    {
        var current = _guiSettings.Current;
        if (window is not null)
        {
            current.Window = window;
        }
        if (logPaneHeight is { } height)
        {
            current.LogPaneHeight = height;
        }
        try
        {
            await _guiSettings.SaveAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.AppendFileOnly($"Couldn't save the window layout: {e.Message}");
        }
    }

    partial void OnSelectedNavItemChanged(NavItem? value)
    {
        if (_syncingSelection || value is null || value == CurrentNavItem)
        {
            return;
        }
        _ = _navigation.NavigateAsync(value.Key);
    }

    /// <summary>The navigation host: asks the current page before leaving, then shows the new one.</summary>
    private async Task<bool> ShowPageAsync(PageKey page, string? section)
    {
        var target = NavItems.FirstOrDefault(n => n.Key == page);
        if (target is null)
        {
            _log.AppendFileOnly($"There's no {page} page in this version.");
            SelectWithoutNavigating(CurrentNavItem);
            return false;
        }
        if (CurrentNavItem is { Page: IPageViewModel leaving } current && current != target)
        {
            bool leave;
            try
            {
                leave = await leaving.ConfirmLeaveAsync();
            }
            catch (Exception e)
            {
                _log.Append($"Error while leaving {current.Name}: {e.Message}");
                leave = true;
            }
            if (!leave)
            {
                SelectWithoutNavigating(current);
                return false;
            }
        }
        CurrentNavItem = target;
        SelectWithoutNavigating(target);
        if (target.Page is IPageViewModel arriving)
        {
            try
            {
                await arriving.OnNavigatedToAsync(section);
            }
            catch (Exception e)
            {
                _log.Append($"Error while opening {target.Name}: {e.Message}");
                _log.AppendFileOnly(e.ToString());
            }
        }
        return true;
    }

    private void SelectWithoutNavigating(NavItem? item)
    {
        _syncingSelection = true;
        try
        {
            SelectedNavItem = item;
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void OnRunStarted(string name, OperationKind? kind)
    {
        _runningName = name;
        _runningKind = kind;
        LockMessage = ShellText.LockMessage(kind);
        IsBusy = true;
        StatusText = $"{name}…";
        StatusState = Controls.StatusState.Running;
        SyncProgress();
    }

    private void OnRunCompleted(string name, OperationResult result)
    {
        IsBusy = false;
        _runningName = null;
        _runningKind = null;
        StatusText = ShellText.Completed(name, result);
        StatusState = ShellText.CompletedState(result);
        SyncProgress();
    }

    private void OnProgressChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ProgressTracker.OverallFraction):
            case nameof(ProgressTracker.Stage):
                SyncProgress();
                break;
            case nameof(ProgressTracker.CurrentItem) when IsBusy && _progress.CurrentItem.Length > 0:
                StatusText = _progress.Stage.Length > 0
                    ? $"{_progress.Stage}: {_progress.CurrentItem}"
                    : _progress.CurrentItem;
                break;
        }
    }

    private void SyncProgress()
    {
        var fraction = IsBusy ? _progress.OverallFraction : null;
        OverallProgress = fraction ?? 0;
        IsProgressIndeterminate = IsBusy && fraction is null;
        ProgressPercent = ShellText.StatusPercent(fraction);
        var stage = _progress.Stage.Length > 0 ? _progress.Stage : _runningName;
        WindowTitle = ShellText.WindowTitle(IsBusy, fraction, stage);
        OnPropertyChanged(nameof(ShowStatusProgress));
    }

    private void OnUpdateStatusChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(UpdateStatusService.PendingCount) or nameof(UpdateStatusService.AppUpdate))
        {
            SyncUpdateStatus();
        }
    }

    private void SyncUpdateStatus()
    {
        _updatesItem.BadgeText = ShellText.Badge(_updateStatus.PendingCount);
        _updatesItem.Tip = ShellText.UpdatesNavTip(_updatesItem.Name, _updateStatus.PendingCount);
        var update = _updateStatus.AppUpdate;
        HasAppUpdate = update is not null;
        VersionTip = update is null
            ? "About this app and its updates"
            : $"{ShellText.Version(update.Version)} is available";
        if (update is null || SameVersion(update.Version, _guiSettings.Current.DismissedAppVersion))
        {
            _alerts.Remove(AppUpdateAlertId);
            return;
        }
        var version = ShellText.Version(update.Version);
        _alerts.Set(
            new AppAlert(
                AppUpdateAlertId,
                AlertSeverity.Info,
                $"Stalker GAMMA GUI {version} is available",
                $"You have {VersionText}. Your settings and GAMMA install stay as they are.",
                [
                    new AlertAction("View", () => _navigation.Navigate(PageKey.Settings, ApplicationSection)),
                    new AlertAction("Release notes", () => OpenReleaseNotes(update.ReleaseUrl)),
                    new AlertAction("Later", () => _ = DismissAppUpdateAsync(update.Version)),
                ],
                Dismissible: false
            )
        );
    }

    private static bool SameVersion(string a, string? b) =>
        b is not null && ShellText.Version(a).Equals(ShellText.Version(b), StringComparison.OrdinalIgnoreCase);

    private void OpenReleaseNotes(string url)
    {
        var (ok, message) = _dialogs.OpenUrl(url);
        if (!ok)
        {
            _log.Append($"Couldn't open the release notes: {message}");
        }
    }

    private async Task DismissAppUpdateAsync(string version)
    {
        _alerts.Remove(AppUpdateAlertId);
        _guiSettings.Current.DismissedAppVersion = version;
        try
        {
            await _guiSettings.SaveAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.AppendFileOnly($"Couldn't save the skipped app version: {e.Message}");
        }
    }

    private void SyncGameRunningAlert()
    {
        if (!_gameProcess.IsAnyRunning)
        {
            _alerts.Remove(GameRunningAlertId);
            return;
        }
        _alerts.Set(
            new AppAlert(
                GameRunningAlertId,
                AlertSeverity.Warning,
                "Mod Organizer or the game is running",
                "Close it before changing mods, profiles or applying updates. Mod Organizer will overwrite changes made while it is open.",
                [],
                Dismissible: false
            )
        );
    }

    private void ShowDependencyAlert(string reason)
    {
        var firstLine = ShellText.FirstLine(reason);
        _alerts.Set(
            new AppAlert(
                DependencyAlertId,
                AlertSeverity.Danger,
                "A required component is missing",
                firstLine,
                [
                    new AlertAction("Copy details", () => _ = _dialogs.CopyTextAsync(reason)),
                    new AlertAction("Show details", Log.Show, Primary: true),
                ],
                Dismissible: true
            )
        );
    }

    private void ShowSettingsAlert(SettingsService settings)
    {
        switch (settings.LoadStatus)
        {
            case SettingsLoadStatus.Corrupt:
                var backup = settings.CorruptBackupPath;
                _alerts.Set(
                    new AppAlert(
                        SettingsAlertId,
                        AlertSeverity.Warning,
                        "Your settings file was damaged",
                        backup is null
                            ? "settings.json couldn't be read, so the app started with empty settings."
                            : $"settings.json couldn't be read, so the app started with empty settings. The damaged file was kept as {backup}.",
                        backup is null ? [] : [new AlertAction("Show file", () => _dialogs.Reveal(backup))],
                        Dismissible: true
                    )
                );
                break;
            case SettingsLoadStatus.Unreadable:
                var command = $"sudo chown \"$USER\" '{settings.SettingsPath}'";
                _alerts.Set(
                    new AppAlert(
                        SettingsAlertId,
                        AlertSeverity.Danger,
                        "Settings can't be saved",
                        $"{Strings.SettingsReadOnly} This usually means it belongs to another user. Run: {command}",
                        [new AlertAction("Copy command", () => _ = _dialogs.CopyTextAsync(command), Primary: true)],
                        Dismissible: false
                    )
                );
                break;
        }
    }

    private void SyncAlerts()
    {
        Alerts.Clear();
        foreach (var alert in _alerts.Alerts)
        {
            var id = alert.Id;
            Alerts.Add(
                new AlertItem(
                    alert.Severity,
                    alert.Title,
                    alert.Message,
                    [.. alert.Actions.Select(a => new AlertActionItem(a.Label, new RelayCommand(a.Run), a.Primary))],
                    alert.Dismissible,
                    new RelayCommand(() => _alerts.Remove(id))
                )
            );
        }
    }

    [RelayCommand]
    private void Cancel() => _runner.Cancel();

    /// <summary>The version in the rail footer opens the app's own settings and updates.</summary>
    [RelayCommand]
    private void OpenAppSettings() => _navigation.Navigate(PageKey.Settings, ApplicationSection);

    private readonly OperationRunner _runner;
    private readonly LogService _log;
    private readonly NavigationService _navigation;
    private readonly AppAlertsService _alerts;
    private readonly IDialogService _dialogs;
    private readonly ProgressTracker _progress;
    private readonly GameProcessService _gameProcess;
    private readonly UpdateStatusService _updateStatus;
    private readonly GuiSettingsService _guiSettings;
    private readonly NotificationService _notifications;
    private readonly NavItem _updatesItem;
    private bool _syncingSelection;
    private string? _runningName;
    private OperationKind? _runningKind;
}
