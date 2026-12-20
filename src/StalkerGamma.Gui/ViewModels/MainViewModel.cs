using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Stalker.Gamma.GammaInstallerServices;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;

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

    public ObservableCollection<NavItem> NavItems { get; }
    public ObservableCollection<string> LogLines { get; } = [];

    /// <summary>App-wide banners shown above every page.</summary>
    public ObservableCollection<AlertItem> Alerts { get; } = [];

    /// <summary>The rail's highlighted entry; changing it asks to move to that page.</summary>
    [ObservableProperty]
    public partial NavItem? SelectedNavItem { get; set; }

    /// <summary>The page shown, which lags <see cref="SelectedNavItem"/> while leaving is confirmed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPageLocked))]
    public partial NavItem? CurrentNavItem { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPageLocked))]
    public partial bool IsBusy { get; set; }

    public bool IsPageLocked => IsBusy && CurrentNavItem?.LockDuringRun == true;

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Ready";

    [ObservableProperty]
    public partial double OverallProgress { get; set; }

    [ObservableProperty]
    public partial bool LogPaneOpen { get; set; }

    /// <summary>Tail the log pane. Off lets you scroll back without a running install yanking you down.</summary>
    [ObservableProperty]
    public partial bool FollowLog { get; set; } = true;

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
        InstallStateService installState
    )
    {
        _runner = runner;
        _log = log;
        _navigation = navigation;
        _alerts = alerts;
        _dialogs = dialogs;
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
        navigation.SetHost(ShowPageAsync);
        alerts.Alerts.CollectionChanged += (_, _) => SyncAlerts();
        log.LineAdded += line =>
            Dispatcher.UIThread.Post(() =>
            {
                LogLines.Add(line);
                while (LogLines.Count > 2000)
                {
                    LogLines.RemoveAt(0);
                }
                // Mirror activity into the status bar during an operation so steps that
                // report no engine progress (protontricks, prefix creation) aren't silent
                // with the log pane closed. First line only: multi-line entries are error
                // dumps that belong in the pane, not squeezed into one status row.
                if (IsBusy)
                {
                    var text = StripTimestamp(line);
                    var newline = text.IndexOf('\n');
                    StatusText = (newline >= 0 ? text[..newline] : text).Trim();
                }
            });

        static string StripTimestamp(string line) =>
            line.Length > 10 && line[0] == '[' && line[9] == ']' ? line[10..] : line;

        runner.Started += name =>
            Dispatcher.UIThread.Post(() =>
            {
                IsBusy = true;
                OverallProgress = 0;
                StatusText = $"{name}…";
            });
        runner.Completed += (name, result) =>
            Dispatcher.UIThread.Post(() =>
            {
                IsBusy = false;
                StatusText = result.Outcome switch
                {
                    OperationOutcome.Succeeded => $"{name}: done",
                    OperationOutcome.Cancelled => $"{name}: cancelled",
                    _ => $"{name} failed: {result.Friendly?.Title ?? result.Error?.Message}",
                };
                if (result.Outcome == OperationOutcome.Failed)
                {
                    LogPaneOpen = true;
                }
            });

        // The engine fires progress from many download threads at high frequency; sample it
        // down before touching the UI thread.
        Observable
            .FromEventPattern<GammaProgress.GammaInstallProgressEventArgs>(
                h => gammaProgress.ProgressChanged += h,
                h => gammaProgress.ProgressChanged -= h
            )
            .Select(x => x.EventArgs)
            .Sample(TimeSpan.FromMilliseconds(150))
            .Subscribe(e =>
                Dispatcher.UIThread.Post(() =>
                {
                    if (!IsBusy)
                    {
                        return;
                    }
                    StatusText =
                        $"{e.Name} — {e.ProgressType.GetHumanReadableString()} {e.GetHumanReadableProgress()} [{e.Complete}/{e.Total}]";
                    OverallProgress = e.Total > 0 ? (double)e.Complete / e.Total : 0;
                })
            );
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
            log.Append($"Dependency check failed:\n{reason}");
            ShowDependencyAlert(reason);
        }
        ShowSettingsAlert(settingsService);

        // Once GAMMA is in place the player comes back to play it; before that, to install it.
        _ = navigation.NavigateAsync(installState.Current.GammaInstalled ? PageKey.Home : PageKey.Install);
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

    private void ShowDependencyAlert(string reason)
    {
        var firstLine = reason.Split('\n', 2)[0].Trim();
        _alerts.Set(
            new AppAlert(
                DependencyAlertId,
                AlertSeverity.Danger,
                "A required component is missing",
                firstLine,
                [
                    new AlertAction("Copy details", () => _ = _dialogs.CopyTextAsync(reason)),
                    new AlertAction("Show details", () => LogPaneOpen = true, Primary: true),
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

    [RelayCommand]
    private void ToggleLogPane() => LogPaneOpen = !LogPaneOpen;

    /// <summary>"See log" is useless if you can't get the log out of the app.</summary>
    [RelayCommand]
    private async Task CopyLogAsync()
    {
        if (await _dialogs.CopyTextAsync(string.Join('\n', LogLines)))
        {
            StatusText = $"Copied {LogLines.Count} log line(s) to the clipboard";
        }
    }

    [RelayCommand]
    private void ClearLog() => LogLines.Clear();

    [RelayCommand]
    private void OpenLogFile()
    {
        var (ok, message) = _dialogs.Reveal(_log.LogFilePath);
        StatusText = ok ? $"Log folder: {message}" : message;
    }

    private readonly OperationRunner _runner;
    private readonly LogService _log;
    private readonly NavigationService _navigation;
    private readonly AppAlertsService _alerts;
    private readonly IDialogService _dialogs;
    private bool _syncingSelection;
}
