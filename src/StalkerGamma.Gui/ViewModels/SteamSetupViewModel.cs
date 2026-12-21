using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Shell;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.ViewModels;

/// <summary>One line of the Steam page's requirements checklist.</summary>
public sealed partial class RequirementRow(string name) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady))]
    public partial StatusState State { get; set; } = StatusState.Pending;

    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    /// <summary>A terminal command that fixes it, shown with a copy button.</summary>
    [ObservableProperty]
    public partial string? FixCommand { get; set; }

    [ObservableProperty]
    public partial string? FixActionText { get; set; }

    [ObservableProperty]
    public partial ICommand? FixAction { get; set; }

    /// <summary>Ready, or ready with a caveat the detail explains.</summary>
    public bool IsReady => State is StatusState.Ok or StatusState.Warning;

    public void Set(StatusState state, string detail, string? fixCommand = null)
    {
        State = state;
        Detail = detail;
        FixCommand = fixCommand;
        FixActionText = null;
        FixAction = null;
    }
}

/// <summary>One step of a Steam setup, repair or removal, as the stepper shows it.</summary>
public sealed partial class SetupStep(string name, bool isLast) : ObservableObject
{
    public string Name { get; } = name;

    /// <summary>The last step has no line down to a next one.</summary>
    public bool IsLast { get; } = isLast;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(IsDone))]
    public partial StatusState State { get; set; } = StatusState.Pending;

    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    public bool IsRunning => State == StatusState.Running;

    public bool IsDone => State is StatusState.Ok or StatusState.Skipped or StatusState.Warning;

    public void Apply(StepState state, string detail)
    {
        State = ToStatus(state);
        Detail = detail;
    }

    public static StatusState ToStatus(StepState state) =>
        state switch
        {
            StepState.Running => StatusState.Running,
            StepState.Ok => StatusState.Ok,
            StepState.Failed => StatusState.Failed,
            StepState.Skipped => StatusState.Skipped,
            StepState.Warning => StatusState.Warning,
            _ => StatusState.Pending,
        };
}

public sealed record RendererOption(DxVariant Variant, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// The Steam page: a checklist of what Steam setup needs, the shortcut as Steam has it now,
/// the launch preferences, and the setup, repair and removal runs with their steps.
/// </summary>
public partial class SteamSetupViewModel : ViewModelBase, IPageViewModel
{
    public const int RequirementCount = 5;

    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan DownloadReportInterval = TimeSpan.FromMilliseconds(200);

    public SteamSetupViewModel(
        SettingsService settings,
        GuiSettingsService guiSettings,
        OperationRunner runner,
        ProgressTracker progress,
        SteamPreflightService preflight,
        SteamIntegrationService integration,
        CompatToolCatalog catalog,
        ShortcutsVdfService shortcuts,
        ProtontricksService protontricks,
        ProtonDownloadService protonDownload,
        DiskInfoService disk,
        GameProcessService gameProcess,
        IDialogService dialogs,
        NavigationService navigation,
        ActivityLog activityLog
    )
    {
        _settings = settings;
        _guiSettings = guiSettings;
        _runner = runner;
        _progress = progress;
        _preflight = preflight;
        _integration = integration;
        _catalog = catalog;
        _shortcuts = shortcuts;
        _protontricks = protontricks;
        _protonDownload = protonDownload;
        _disk = disk;
        _gameProcess = gameProcess;
        _dialogs = dialogs;
        _navigation = navigation;
        _activityLog = activityLog;

        Renderers = RendererOptions(hasAvx: true);
        SelectedRenderer = Renderers[0];

        runner.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OperationRunner.IsBusy))
            {
                Dispatcher.UIThread.Post(UpdateActions);
            }
        };
        gameProcess.Changed += () => Dispatcher.UIThread.Post(UpdateBlockers);
        settings.ActiveProfileChanged += () => Dispatcher.UIThread.Post(() => _ = RefreshAsync(refreshProtontricks: false));
    }

    // ---- Page state -------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLoading), nameof(ShowContent))]
    public partial bool HasProfile { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLoading), nameof(ShowContent))]
    public partial bool HasChecked { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLoading))]
    public partial bool IsChecking { get; private set; }

    public bool ShowLoading => HasProfile && !HasChecked;

    public bool ShowContent => HasProfile && HasChecked;

    /// <summary>The last check's result.</summary>
    public SteamPreflight? Preflight { get; private set; }

    // ---- Requirements -----------------------------------------------------------------------

    public RequirementRow SteamRow { get; } = new("Steam");

    public RequirementRow AccountRow { get; } = new("Steam account");

    public RequirementRow ProtonRow { get; } = new("Proton");

    public RequirementRow ProtontricksRow { get; } = new("protontricks");

    public RequirementRow Mo2Row { get; } = new("Mod Organizer");

    [ObservableProperty]
    public partial string ReadyText { get; private set; } = "";

    [ObservableProperty]
    public partial bool AllReady { get; private set; }

    public ObservableCollection<SteamUser> Users { get; } = [];

    [ObservableProperty]
    public partial SteamUser? SelectedUser { get; set; }

    [ObservableProperty]
    public partial bool ShowUserPicker { get; private set; }

    public ObservableCollection<CompatTool> Tools { get; } = [];

    [ObservableProperty]
    public partial CompatTool? SelectedTool { get; set; }

    [ObservableProperty]
    public partial bool HasTools { get; private set; }

    /// <summary>A Steam folder was found, so Proton can be picked or downloaded into it.</summary>
    [ObservableProperty]
    public partial bool HasSteamFolder { get; private set; }

    [ObservableProperty]
    public partial bool CanPickTool { get; private set; }

    [ObservableProperty]
    public partial bool IsDownloadingGe { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadGeCommand))]
    public partial bool CanDownloadGe { get; private set; }

    /// <summary>Null while the size isn't known yet or the archive is being unpacked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GeIndeterminate))]
    public partial double? GeFraction { get; private set; }

    public bool GeIndeterminate => GeFraction is null;

    [ObservableProperty]
    public partial string GeProgressText { get; private set; } = "";

    // ---- Current setup ----------------------------------------------------------------------

    [ObservableProperty]
    public partial bool InSteam { get; private set; }

    /// <summary>The shortcut's target, Proton, prefix and components are known (in native Steam).</summary>
    [ObservableProperty]
    public partial bool ShowSetupDetails { get; private set; }

    [ObservableProperty]
    public partial string SetupTitle { get; private set; } = "Not in Steam";

    [ObservableProperty]
    public partial string? SetupSubtitle { get; private set; }

    [ObservableProperty]
    public partial string? AppIdText { get; private set; }

    [ObservableProperty]
    public partial string? TargetText { get; private set; }

    [ObservableProperty]
    public partial string? TargetFull { get; private set; }

    [ObservableProperty]
    public partial string? TargetWarning { get; private set; }

    [ObservableProperty]
    public partial string? MappedToolText { get; private set; }

    [ObservableProperty]
    public partial string? ToolWarning { get; private set; }

    [ObservableProperty]
    public partial string PrefixText { get; private set; } = "";

    [ObservableProperty]
    public partial bool PrefixReady { get; private set; }

    [ObservableProperty]
    public partial string ComponentsText { get; private set; } = "";

    [ObservableProperty]
    public partial StatusState ComponentsState { get; private set; }

    // ---- Launch -----------------------------------------------------------------------------

    [ObservableProperty]
    public partial string AppName { get; set; } = SteamIntegrationService.DefaultAppName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OpensMo2), nameof(GoesStraightIn))]
    public partial SteamLaunchMode LaunchMode { get; set; }

    public bool OpensMo2
    {
        get => LaunchMode == SteamLaunchMode.Mo2Window;
        set
        {
            if (value)
            {
                LaunchMode = SteamLaunchMode.Mo2Window;
            }
        }
    }

    public bool GoesStraightIn
    {
        get => LaunchMode == SteamLaunchMode.StraightIn;
        set
        {
            if (value)
            {
                LaunchMode = SteamLaunchMode.StraightIn;
            }
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<RendererOption> Renderers { get; private set; }

    [ObservableProperty]
    public partial RendererOption? SelectedRenderer { get; set; }

    [ObservableProperty]
    public partial bool GameMode { get; set; }

    [ObservableProperty]
    public partial bool MangoHud { get; set; }

    [ObservableProperty]
    public partial bool ProtonLog { get; set; }

    [ObservableProperty]
    public partial string ExtraOptions { get; set; } = "";

    [ObservableProperty]
    public partial bool HasGameMode { get; private set; }

    [ObservableProperty]
    public partial bool HasMangoHud { get; private set; }

    [ObservableProperty]
    public partial string LaunchLineText { get; private set; } = "";

    [ObservableProperty]
    public partial string? LaunchNote { get; private set; }

    [ObservableProperty]
    public partial string LaunchCaption { get; private set; } = AppliedNextTime;

    /// <summary>Install dx8vb and quartz too. On unless the player opts out; saved with the other Steam choices.</summary>
    [ObservableProperty]
    public partial bool ExtraComponents { get; set; } = true;

    // ---- Actions ----------------------------------------------------------------------------

    /// <summary>Bound by the view to grey out actions while an operation runs.</summary>
    public OperationRunner Runner => _runner;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SetupCommand))]
    public partial bool CanSetup { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RepairCommand))]
    public partial bool CanRepair { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    public partial bool CanRemove { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand), nameof(VerifyCommand))]
    public partial bool CanEdit { get; private set; } = true;

    [ObservableProperty]
    public partial bool ShowActions { get; private set; }

    [ObservableProperty]
    public partial string SetupButtonText { get; private set; } = "Add to Steam";

    [ObservableProperty]
    public partial string? ActionHint { get; private set; }

    /// <summary>The run would close Steam: the shortcut or its Proton setting changes.</summary>
    [ObservableProperty]
    public partial bool RestartNeeded { get; private set; } = true;

    /// <summary>A restart is needed and this app is allowed to do it.</summary>
    [ObservableProperty]
    public partial bool ShowRestartConfirm { get; private set; }

    [ObservableProperty]
    public partial bool ConfirmRestart { get; set; }

    // ---- Steps ------------------------------------------------------------------------------

    public ObservableCollection<SetupStep> Steps { get; } = [];

    [ObservableProperty]
    public partial bool ShowSteps { get; private set; }

    [ObservableProperty]
    public partial string StepsTitle { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsRunningSteps { get; private set; }

    // ---- Callouts ---------------------------------------------------------------------------

    [ObservableProperty]
    public partial bool HasFailure { get; private set; }

    [ObservableProperty]
    public partial string FailureTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string FailureMessage { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasSuccess { get; private set; }

    [ObservableProperty]
    public partial string SuccessTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string SuccessMessage { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasWarnings { get; private set; }

    [ObservableProperty]
    public partial string WarningsText { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasBlockers { get; private set; }

    [ObservableProperty]
    public partial string BlockersText { get; private set; } = "";

    [ObservableProperty]
    public partial string BlockersTitle { get; private set; } = "";

    // ---- Manual setup (Flatpak and Snap Steam) ----------------------------------------------

    [ObservableProperty]
    public partial bool IsManual { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ManualAddNumber), nameof(ManualProtonNumber), nameof(ManualComponentsNumber))]
    public partial bool IsFlatpak { get; private set; }

    [ObservableProperty]
    public partial string ManualTarget { get; private set; } = "";

    [ObservableProperty]
    public partial string ManualStartIn { get; private set; } = "";

    [ObservableProperty]
    public partial string ManualProton { get; private set; } = "";

    [ObservableProperty]
    public partial string? ManualProtontricks { get; private set; }

    [ObservableProperty]
    public partial string? ManualOverride { get; private set; }

    /// <summary>Flatpak Steam needs a step before the others: access to the GAMMA folders.</summary>
    public string ManualAddNumber => IsFlatpak ? "2" : "1";

    public string ManualProtonNumber => IsFlatpak ? "3" : "2";

    public string ManualComponentsNumber => IsFlatpak ? "4" : "3";

    public Task OnNavigatedToAsync(string? section) =>
        _runner.IsBusy && IsRunningSteps ? Task.CompletedTask : RefreshAsync(refreshProtontricks: false);

    public Task<bool> ConfirmLeaveAsync()
    {
        FlushSave();
        return Task.FromResult(true);
    }

    /// <summary>Re-reads everything, including whether protontricks was installed meanwhile.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task CheckAsync() => RefreshAsync(refreshProtontricks: true);

    /// <summary>Re-reads the prefix to see which Windows components are in it.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task VerifyAsync() => RefreshAsync(refreshProtontricks: false);

    [RelayCommand]
    private void OpenInstall() => _navigation.Navigate(PageKey.Install);

    [RelayCommand]
    private void ShowLog() => _activityLog.Show();

    [RelayCommand]
    private async Task CopyFailureAsync() => await _dialogs.CopyTextAsync(_failureDetail);

    [RelayCommand]
    private void DismissFailure() => HasFailure = false;

    [RelayCommand]
    private void DismissSuccess() => (HasSuccess, HasWarnings) = (false, false);

    [RelayCommand]
    private void Cancel() => _runner.Cancel();

    [RelayCommand(CanExecute = nameof(CanSetup))]
    private async Task SetupAsync()
    {
        if (_settings.ActiveProfile is not { } p || Preflight is not { Steam: not null } pf || SelectedTool is not { } tool)
        {
            return;
        }
        FlushSave();
        var ctx = _preflight.ToContext(pf, tool, AppName.Trim(), p, BuildChoice(), _host);
        var adding = !InSteam;
        BeginSteps(adding ? "ADDING TO STEAM" : "UPDATING STEAM SETUP", SteamIntegrationService.StepNames, 0);

        SteamSetupResult? outcome = null;
        var result = await _runner.RunAsync(
            "Steam setup",
            async (_, ct) => outcome = await _integration.RunAsync(ctx, ReportStep, ct),
            OperationKind.Steam,
            usesEngine: false
        );
        await FinishAsync(
            result,
            adding ? "GAMMA wasn't added to Steam" : "Steam setup didn't finish",
            () =>
                ShowSuccess(
                    adding ? "GAMMA is in Steam" : "Steam setup is up to date",
                    PlayHint(ctx.AppName),
                    outcome?.Warnings ?? []
                )
        );
    }

    [RelayCommand(CanExecute = nameof(CanRepair))]
    private async Task RepairAsync()
    {
        if (
            _settings.ActiveProfile is not { } p
            || Preflight is not { Steam: not null, Shortcut: { } shortcut } pf
            || (pf.Tools.FirstOrDefault(t => t.InternalName == pf.MappedTool) ?? SelectedTool) is not { } tool
        )
        {
            return;
        }
        var ctx = _preflight.ToContext(pf, tool, shortcut.AppName, p, BuildChoice(), _host);
        BeginSteps(
            "REPAIRING PREREQUISITES",
            SteamIntegrationService.StepNames[SteamIntegrationService.FirstRepairStep..],
            SteamIntegrationService.FirstRepairStep
        );
        var result = await _runner.RunAsync(
            "Repair prerequisites",
            (_, ct) => _integration.RepairAsync(ctx, ReportStep, ct),
            OperationKind.Steam,
            usesEngine: false
        );
        await FinishAsync(
            result,
            "Prerequisites weren't repaired",
            () => ShowSuccess("Prerequisites are installed", "The Proton prefix has every Windows component GAMMA needs.", [])
        );
    }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveAsync()
    {
        if (Preflight is not { Steam: { } steam, Shortcut: { } shortcut, Mo2Exe: { } mo2Exe } pf)
        {
            return;
        }
        const string title = "Remove GAMMA from Steam?";
        const string message =
            "The shortcut, its Proton setting and its artwork go. Steam closes and opens again if it's running. Your GAMMA install stays as it is.";
        bool deletePrefix;
        if (pf.PrefixExists)
        {
            var answer = await _dialogs.ConfirmWithOptionAsync(
                title,
                message,
                "Remove from Steam",
                _prefixBytes is { } bytes ? $"Also delete the Proton prefix ({DiskInfoService.FormatBytes(bytes)})" : "Also delete the Proton prefix",
                "It holds the Windows components. Adding GAMMA to Steam again makes a new one.",
                danger: true
            );
            if (answer is not { } delete)
            {
                return;
            }
            deletePrefix = delete;
        }
        else if (await _dialogs.ConfirmAsync(title, message, "Remove from Steam", danger: true))
        {
            deletePrefix = false;
        }
        else
        {
            return;
        }
        BeginSteps("REMOVING FROM STEAM", SteamIntegrationService.RemoveStepNames, 0);
        var result = await _runner.RunAsync(
            "Remove from Steam",
            (_, ct) => _integration.RemoveAsync(steam, Path.GetDirectoryName(mo2Exe)!, deletePrefix, ReportStep, ct),
            OperationKind.Steam,
            usesEngine: false
        );
        await FinishAsync(
            result,
            "GAMMA wasn't removed from Steam",
            () =>
                ShowSuccess(
                    "Removed from Steam",
                    deletePrefix
                        ? $"\"{shortcut.AppName}\" and its Proton prefix are gone. Your GAMMA install is untouched."
                        : $"\"{shortcut.AppName}\" is no longer in your Steam library. Your GAMMA install is untouched.",
                    []
                )
        );
    }

    [RelayCommand(CanExecute = nameof(CanDownloadGe))]
    private async Task DownloadGeAsync()
    {
        if (Preflight?.Discovery is not { } discovery || (discovery.Root ?? ManualRoot(discovery)) is not { } steamRoot)
        {
            return;
        }
        HasFailure = false;
        HasSuccess = false;
        IsDownloadingGe = true;
        GeFraction = null;
        GeProgressText = "Looking up the latest release";
        UpdateActions();

        string? installedTool = null;
        var result = await _runner.RunAsync(
            "Download GE-Proton",
            async (_, ct) =>
            {
                var release = await _protonDownload.GetLatestAsync(ct);
                Dispatcher.UIThread.Post(() => ReportDownload(release, 0));
                var clock = Stopwatch.StartNew();
                var lastReport = TimeSpan.Zero;
                var bytes = new SyncProgress(done =>
                {
                    if (done < release.Size && clock.Elapsed - lastReport < DownloadReportInterval)
                    {
                        return;
                    }
                    lastReport = clock.Elapsed;
                    Dispatcher.UIThread.Post(() => ReportDownload(release, done));
                });
                installedTool = (await _protonDownload.InstallAsync(release, steamRoot, bytes, ct)).InternalName;
            },
            OperationKind.Other,
            usesEngine: false
        );
        IsDownloadingGe = false;
        if (result.Outcome == OperationOutcome.Failed)
        {
            ShowFailure("GE-Proton didn't download", result);
        }
        if (installedTool is not null)
        {
            _preferredTool = installedTool;
        }
        await RefreshAsync(refreshProtontricks: false);
    }

    /// <summary>The failure explained for a Steam run, worded for this page (there's no Resume here).</summary>
    internal static (string Title, string Message) DescribeFailure(string title, Exception error)
    {
        if (error is TimeoutException)
        {
            return (title, error.Message);
        }
        var friendly = FailureAdvisor.Describe(error);
        return friendly.Kind switch
        {
            FailureKind.DiskFull => (friendly.Title, "Free up space on the drive that holds Steam, then try again."),
            FailureKind.Permission => (
                friendly.Title,
                "A Steam or GAMMA folder belongs to another user, often root after running something with sudo. Make sure they belong to you, then try again."
            ),
            FailureKind.Network or FailureKind.Dns => (friendly.Title, "Check that you're online, then try again."),
            FailureKind.GameRunning => (friendly.Title, friendly.Message),
            _ => (title, friendly.Message),
        };
    }

    /// <summary>The renderer choices, with Auto saying what it picks on this computer.</summary>
    internal static IReadOnlyList<RendererOption> RendererOptions(bool hasAvx) =>
        [
            new(DxVariant.Auto, hasAvx ? "Automatic (DX11-AVX)" : "Automatic (DX11)"),
            new(DxVariant.Dx11Avx, "DX11-AVX"),
            new(DxVariant.Dx11, "DX11"),
            new(DxVariant.Dx10Avx, "DX10-AVX"),
            new(DxVariant.Dx10, "DX10"),
        ];

    /// <summary><paramref name="installed"/> of <paramref name="total"/> Windows components, in words.</summary>
    internal static (string Text, StatusState State) DescribeComponents(int installed, int total) =>
        installed >= total ? ($"All {total} Windows components installed", StatusState.Ok)
        : installed == 0 ? ("No Windows components installed yet", StatusState.Warning)
        : ($"{installed} of {total} Windows components installed", StatusState.Warning);

    private const string AppliedNextTime = "Applied the next time setup runs.";

    private static string PlayHint(string appName) =>
        $"Find \"{appName}\" in your Steam library and press Play.";

    private async Task RefreshAsync(bool refreshProtontricks)
    {
        var profile = _settings.ActiveProfile;
        HasProfile = profile is not null;
        if (profile is null)
        {
            HasChecked = false;
            _profileKey = null;
            return;
        }
        var key = SteamIntegrationService.GammaKey(profile.Gamma);
        if (key != _profileKey)
        {
            _profileKey = key;
            HasChecked = false;
            HasFailure = false;
            HasSuccess = false;
            HasWarnings = false;
            ShowSteps = false;
            LoadChoice(_preflight.SavedChoice(profile));
        }

        var generation = ++_checkGeneration;
        IsChecking = true;
        try
        {
            var userId = SelectedUser?.Id3 ?? _savedChoice?.SteamUserId;
            var appName = string.IsNullOrWhiteSpace(AppName) ? null : AppName.Trim();
            var inspection = await Task.Run(() => InspectAsync(profile, userId, appName, refreshProtontricks));
            if (generation != _checkGeneration)
            {
                return;
            }
            // Before Apply: the actions only show once the page counts as checked.
            HasChecked = true;
            Apply(profile, inspection);
            _prefixBytes = null;
            if (inspection.Preflight is { Steam: { } steam, Shortcut: { } shortcut, PrefixExists: true })
            {
                var size = await PrefixSizeAsync(steam, shortcut.UnsignedAppId);
                if (generation == _checkGeneration && size is { } bytes)
                {
                    _prefixBytes = bytes;
                    PrefixText = $"Ready, {DiskInfoService.FormatBytes(bytes)}";
                }
            }
        }
        catch (Exception e) when (generation == _checkGeneration)
        {
            // The checks catch what they expect; anything else still has to leave the page usable.
            FailureTitle = "Couldn't check Steam";
            FailureMessage = e.Message;
            _failureDetail = e.ToString();
            HasFailure = true;
            HasChecked = true;
            UpdateActions();
        }
        finally
        {
            if (generation == _checkGeneration)
            {
                IsChecking = false;
            }
        }
    }

    private sealed record Inspection(
        SteamPreflight Preflight,
        LaunchHost Host,
        string? ManualRoot,
        IReadOnlyList<SteamUser> Users,
        IReadOnlyList<CompatTool> Tools,
        ShortcutEntry? ManualShortcut,
        IReadOnlyList<string>? MissingComponents
    );

    /// <summary>Everything the page shows, read off the UI thread.</summary>
    private async Task<Inspection> InspectAsync(CliProfile p, string? userId, string? appName, bool refreshProtontricks)
    {
        var pf = await _preflight.CheckAsync(p, userId, refreshProtontricks, CancellationToken.None);
        var host = LaunchHost.Detect();
        var gamma = pf.Mo2Exe is null ? p.Gamma : Path.GetDirectoryName(pf.Mo2Exe)!;

        var manualRoot = ManualRoot(pf.Discovery);
        IReadOnlyList<SteamUser> users = pf.Discovery.Users;
        IReadOnlyList<CompatTool> tools = pf.Tools;
        ShortcutEntry? manualShortcut = null;
        if (manualRoot is not null)
        {
            try
            {
                users = SteamLocator.ReadUsers(manualRoot);
                tools = _catalog.Scan(manualRoot);
                var id = users.Any(u => u.Id3 == userId) ? userId : users.FirstOrDefault()?.Id3;
                if (id is not null)
                {
                    manualShortcut = _shortcuts.FindForGamma(new SteamInstallation(manualRoot, id), gamma, appName);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }

        IReadOnlyList<string>? missing = null;
        if (pf is { Steam: { } steam, Shortcut: { } shortcut, PrefixExists: true })
        {
            missing = _protontricks.MissingComponents(steam, shortcut.UnsignedAppId, ProtontricksService.Components(extras: true));
        }
        return new Inspection(pf, host, manualRoot, users, tools, manualShortcut, missing);
    }

    private void Apply(CliProfile p, Inspection inspection)
    {
        var pf = inspection.Preflight;
        Preflight = pf;
        _lastInspection = inspection;
        _host = inspection.Host;
        _applying = true;
        try
        {
            HasGameMode = _host.HasGameMode;
            HasMangoHud = _host.HasMangoHud;
            var renderer = SelectedRenderer?.Variant ?? _savedChoice?.DxVariant ?? DxVariant.Auto;
            Renderers = RendererOptions(_host.HasAvx);
            SelectedRenderer = Renderers.First(r => r.Variant == renderer);

            Sync(Users, inspection.Users);
            var userId = pf.Steam?.UserId ?? SelectedUser?.Id3 ?? _savedChoice?.SteamUserId;
            SelectedUser = Users.FirstOrDefault(u => u.Id3 == userId) ?? Users.FirstOrDefault();
            ShowUserPicker = Users.Count > 1;

            Sync(Tools, inspection.Tools);
            var wanted = _preferredTool ?? SelectedTool?.InternalName ?? _savedChoice?.CompatToolInternalName;
            _preferredTool = null;
            SelectedTool =
                Tools.FirstOrDefault(t => t.InternalName == wanted)
                ?? Tools.FirstOrDefault(t => t.InternalName == pf.MappedTool)
                ?? Tools.FirstOrDefault();
            HasTools = Tools.Count > 0;
            HasSteamFolder = (pf.Discovery.Root ?? inspection.ManualRoot) is not null;
        }
        finally
        {
            _applying = false;
        }

        IsManual = inspection.ManualRoot is not null;
        IsFlatpak = IsManual && inspection.ManualRoot == pf.Discovery.FlatpakRoot;

        UpdateRequirements(pf, inspection);
        UpdateCurrentSetup(pf, inspection);
        UpdateManual(p, pf, inspection);
        UpdateLaunchLine();
        UpdateBlockers();
    }

    private void UpdateRequirements(SteamPreflight pf, Inspection inspection)
    {
        var home = HostCommands.Home();
        var discovery = pf.Discovery;
        var root = discovery.Root ?? inspection.ManualRoot;

        if (discovery.Root is not null)
        {
            SteamRow.Set(StatusState.Ok, HostCommands.Tilde(discovery.Root, home));
        }
        else if (inspection.ManualRoot is not null)
        {
            var kind = IsFlatpak ? "Flatpak" : "Snap";
            SteamRow.Set(
                StatusState.Warning,
                $"{kind} Steam at {HostCommands.Tilde(inspection.ManualRoot, home)}. It can't be set up automatically; follow the steps below."
            );
        }
        else
        {
            SteamRow.Set(StatusState.Failed, "Not installed. Install Steam from your software center, sign in once, then press Check again.");
        }

        if (root is null)
        {
            AccountRow.Set(StatusState.Pending, "Needs Steam");
        }
        else if (SelectedUser is null)
        {
            AccountRow.Set(StatusState.Failed, "Nobody has signed in yet. Open Steam, sign in once, then press Check again.");
        }
        else
        {
            UpdateAccountDetail();
        }

        if (root is null)
        {
            ProtonRow.Set(StatusState.Pending, "Needs Steam");
        }
        else if (SelectedTool is null)
        {
            ProtonRow.Set(StatusState.Failed, "None found. Install Proton Experimental from your Steam library, or download GE-Proton.");
        }
        else
        {
            UpdateToolDetail();
        }

        if (pf.Protontricks is not { } pt)
        {
            ProtontricksRow.Set(
                StatusState.Failed,
                $"Not installed. {pf.Distro.ProtontricksInstallHint}",
                pf.Distro.ProtontricksInstallCommand
            );
        }
        else if (!pt.Ready)
        {
            ProtontricksRow.Set(
                StatusState.Failed,
                $"Needs {string.Join(" and ", pt.MissingTools)}. Install them with the command below, then press Check again.",
                pf.Distro.WinetricksInstallCommand
            );
        }
        else
        {
            var version = pt.Version is null ? "Installed" : $"Version {pt.Version}";
            ProtontricksRow.Set(
                StatusState.Ok,
                pt.Source == ProtontricksSource.Flatpak ? $"{version}, from Flathub" : $"{version}, {HostCommands.Tilde(pt.Executable, home)}"
            );
        }

        if (pf.Mo2Installed && pf.Mo2Exe is not null)
        {
            Mo2Row.Set(StatusState.Ok, HostCommands.Tilde(pf.Mo2Exe, home));
        }
        else
        {
            Mo2Row.Set(StatusState.Failed, "Not installed yet. Install GAMMA first.");
            Mo2Row.FixActionText = "Go to Install";
            Mo2Row.FixAction = OpenInstallCommand;
        }

        UpdateReadyCount();
    }

    private void UpdateReadyCount()
    {
        var ready = new[] { SteamRow, AccountRow, ProtonRow, ProtontricksRow, Mo2Row }.Count(r => r.IsReady);
        ReadyText = $"{ready} of {RequirementCount} ready";
        AllReady = ready == RequirementCount;
    }

    private void UpdateAccountDetail()
    {
        if (SelectedUser is not { } user || Preflight is not { } pf)
        {
            return;
        }
        var protontricksUser = IsManual ? Users.FirstOrDefault()?.Id3 : pf.Discovery.DefaultUserId;
        var nextSignIn = IsManual ? Users.FirstOrDefault(u => u.MostRecent) : pf.Discovery.User(pf.Discovery.MostRecentUserId);
        if (Users.Count > 1 && user.Id3 != protontricksUser)
        {
            AccountRow.Set(
                StatusState.Warning,
                $"protontricks only sees the account that signed in last. Sign in to Steam as {user.DisplayName} once before setup."
            );
        }
        else if (nextSignIn is not null && nextSignIn.Id3 != user.Id3)
        {
            AccountRow.Set(
                StatusState.Warning,
                $"Signed in last, but Steam signs in as {nextSignIn.DisplayName} next. If you play on {nextSignIn.DisplayName}, pick that account and sign in as it once before setup."
            );
        }
        else
        {
            AccountRow.Set(StatusState.Ok, Users.Count > 1 ? "Signed in last" : user.DisplayName);
        }
        UpdateReadyCount();
    }

    private void UpdateToolDetail()
    {
        if (SelectedTool is not { } tool)
        {
            return;
        }
        var home = HostCommands.Home();
        ProtonRow.Set(StatusState.Ok, tool.IsValve ? "From your Steam library" : HostCommands.Tilde(tool.Directory, home));
        UpdateReadyCount();
    }

    private void UpdateCurrentSetup(SteamPreflight pf, Inspection inspection)
    {
        var shortcut = pf.Shortcut ?? inspection.ManualShortcut;
        InSteam = shortcut is not null;
        ShowSetupDetails = InSteam && !IsManual;
        AppIdText = shortcut is null ? null : $"App ID {shortcut.UnsignedAppId}";
        var place = IsManual ? (IsFlatpak ? "Flatpak Steam" : "Snap Steam") : "Steam";
        SetupTitle = shortcut is null ? "Not in Steam" : $"In {place} as \"{shortcut.AppName}\"";
        SetupSubtitle =
            IsManual ? "This Steam can't be set up automatically. Follow the steps below, then press Check again."
            : shortcut is null ? "Add GAMMA to your Steam library to play it with Proton."
            : null;

        TargetText = null;
        TargetFull = null;
        TargetWarning = null;
        MappedToolText = null;
        ToolWarning = null;
        PrefixReady = false;
        PrefixText = "";
        if (shortcut is null || IsManual)
        {
            return;
        }

        var exe = shortcut.Exe.Trim('"');
        TargetFull = exe;
        TargetText = HostCommands.Tilde(exe);
        if (
            pf.Mo2Exe is not null
            && ShortcutsVdfService.NormalizeExe(shortcut.Exe) != ShortcutsVdfService.NormalizeExe(pf.Mo2Exe)
        )
        {
            TargetWarning = "That isn't this profile's GAMMA. Update Steam setup to point it here.";
        }

        if (pf.MappedTool is null)
        {
            MappedToolText = "Not set";
            ToolWarning = "Steam doesn't run it with Proton. Update Steam setup to fix that.";
        }
        else if (pf.Tools.FirstOrDefault(t => t.InternalName == pf.MappedTool) is { } mapped)
        {
            MappedToolText = mapped.DisplayName;
        }
        else
        {
            MappedToolText = pf.MappedTool;
            ToolWarning = "That Proton isn't installed anymore. Pick another below and press Update Steam setup.";
        }

        PrefixReady = pf.PrefixExists;
        PrefixText = pf.PrefixExists ? "Ready" : "Not created yet";
        UpdateComponents();
    }

    private void UpdateComponents()
    {
        if (_lastInspection?.MissingComponents is not { } missing)
        {
            (ComponentsText, ComponentsState) = ("Installed once the prefix exists", StatusState.Pending);
            return;
        }
        var wanted = ProtontricksService.Components(ExtraComponents);
        (ComponentsText, ComponentsState) = DescribeComponents(wanted.Count(c => !missing.Contains(c)), wanted.Count);
    }

    private void UpdateManual(CliProfile p, SteamPreflight pf, Inspection inspection)
    {
        if (!IsManual)
        {
            return;
        }
        var mo2 = pf.Mo2Exe ?? Path.GetFullPath(new Utilities.GammaLayout(p.Gamma).Mo2Exe);
        ManualTarget = $"\"{mo2}\"";
        ManualStartIn = $"\"{Path.GetDirectoryName(mo2)}\"";
        ManualProton = SelectedTool?.DisplayName ?? "Proton Experimental";
        var shortcut = inspection.ManualShortcut;
        ManualProtontricks = shortcut is null
            ? null
            : ProtontricksService.ManualCommand(
                pf.Protontricks,
                shortcut.UnsignedAppId,
                ProtontricksService.Components(ExtraComponents),
                SelectedTool
            );
        ManualOverride = IsFlatpak
            ? "flatpak override --user "
                + string.Join(' ', SteamPreflightService.LaunchPaths(p).Select(path => HostCommands.ShellQuote($"--filesystem={path}")))
                + " com.valvesoftware.Steam"
            : null;
    }

    private void UpdateLaunchLine()
    {
        if (_settings.ActiveProfile is not { } p)
        {
            return;
        }
        var line = SteamLaunchOptions.Build(
            SteamPreflightService.LaunchPaths(p),
            HostCommands.Home(),
            BuildChoice(),
            _host ?? new LaunchHost(HasAvx: true, HasGameMode: false, HasMangoHud: false)
        );
        LaunchLineText = line.Text;
        LaunchNote = line.SkippedPaths.Count == 0
            ? null
            : $"Proton can't reach folders with a colon in their path: {string.Join(", ", line.SkippedPaths.Select(s => HostCommands.Tilde(s)))}. Move GAMMA to a folder without one.";
        if (IsManual)
        {
            LaunchCaption = "Paste these into the shortcut's launch options in Steam.";
        }
        else if (Preflight?.Shortcut is { } shortcut && shortcut.LaunchOptions != line.Text)
        {
            LaunchCaption = "Steam still has the old options. Press Update Steam setup to apply these.";
        }
        else
        {
            LaunchCaption = AppliedNextTime;
        }
        UpdateActions();
    }

    /// <summary>What stops a run that the checklist doesn't show.</summary>
    private void UpdateBlockers()
    {
        var blockers = new List<string>();
        // Without a restart, repair and an up-to-date setup still run; only say what's blocked.
        var restartOnly = true;
        if (Preflight is { } pf)
        {
            if (pf.StartedBySteam)
            {
                blockers.Add(SteamSession.StartedBySteamMessage);
            }
            blockers.AddRange(
                pf.Problems.Where(problem =>
                    problem == SteamPreflightService.NoSteamCommand
                    || problem.StartsWith(SteamPreflightService.ReadFailurePrefix, StringComparison.Ordinal)
                )
            );
            restartOnly = !pf.Problems.Any(problem => problem.StartsWith(SteamPreflightService.ReadFailurePrefix, StringComparison.Ordinal));
        }
        if (_gameProcess.IsAnyRunning)
        {
            restartOnly = false;
            blockers.Add("Close GAMMA and Mod Organizer first. Steam setup changes the Proton prefix they run in.");
        }
        HasBlockers = blockers.Count > 0 && !IsManual;
        BlockersText = string.Join("\n", blockers);
        BlockersTitle = restartOnly ? "Steam can't be restarted from here" : "Steam setup can't run right now";
        UpdateActions();
    }

    private void UpdateActions()
    {
        var pf = Preflight;
        var busy = _runner.IsBusy;
        var gameRunning = _gameProcess.IsAnyRunning;
        var canRestart = pf is { StartedBySteam: false, CanStartSteam: true } && !gameRunning;
        var readable = pf is not null && !pf.Problems.Any(problem => problem.StartsWith(SteamPreflightService.ReadFailurePrefix, StringComparison.Ordinal));
        var ptReady = pf?.Protontricks is { Ready: true };

        RestartNeeded = ComputeRestartNeeded();
        ShowRestartConfirm = RestartNeeded && canRestart;
        ShowActions = HasChecked && !IsManual && pf?.Discovery.Root is not null;
        SetupButtonText = InSteam ? "Update Steam setup" : "Add to Steam";
        CanEdit = !busy;
        CanPickTool = !busy && Tools.Count > 0;
        CanDownloadGe = !busy && pf?.Discovery is { } d && (d.Root ?? ManualRoot(d)) is not null;

        var nameOk = !string.IsNullOrWhiteSpace(AppName);
        CanSetup =
            !busy
            && AllReady
            && readable
            && !gameRunning
            && SelectedTool is not null
            && nameOk
            && (!RestartNeeded || (canRestart && ConfirmRestart));
        CanRepair = !busy && InSteam && readable && ptReady && !gameRunning && SelectedTool is not null;
        CanRemove = !busy && InSteam && readable && !gameRunning && pf is { StartedBySteam: false };

        ActionHint = DescribeActionHint(busy, AllReady, nameOk, RestartNeeded, canRestart, ConfirmRestart);
    }

    /// <summary>Why the main button is greyed out, when the page doesn't already say so next to it.</summary>
    internal static string? DescribeActionHint(
        bool busy,
        bool allReady,
        bool nameOk,
        bool restartNeeded,
        bool canRestart,
        bool confirmRestart
    ) =>
        busy ? null
        : !allReady ? "Finish the requirements below first."
        : !nameOk ? "Enter a name for the Steam shortcut."
        : restartNeeded && !canRestart ? "Steam has to restart for this, and it can't be restarted right now. See the note at the top."
        : restartNeeded && !confirmRestart ? "Tick \"Close Steam and open it again\" to go ahead. Steam reopens on its own."
        : null;

    private bool ComputeRestartNeeded()
    {
        if (
            _settings.ActiveProfile is not { } p
            || Preflight is not { Steam: not null, Shortcut: not null, Mo2Installed: true } pf
            || SelectedTool is not { } tool
            || string.IsNullOrWhiteSpace(AppName)
        )
        {
            return true;
        }
        var ctx = _preflight.ToContext(pf, tool, AppName.Trim(), p, BuildChoice(), _host);
        return _integration.FindUpToDate(ctx) is null;
    }

    private void BeginSteps(string title, IReadOnlyList<string> names, int offset)
    {
        HasFailure = false;
        HasSuccess = false;
        HasWarnings = false;
        Steps.Clear();
        for (var i = 0; i < names.Count; i++)
        {
            Steps.Add(new SetupStep(names[i], i == names.Count - 1));
        }
        _stepOffset = offset;
        StepsTitle = title;
        ShowSteps = true;
        IsRunningSteps = true;
    }

    /// <summary>Called from the run's thread; steps change on the UI thread.</summary>
    private void ReportStep(int index, StepState state, string detail) =>
        Dispatcher.UIThread.Post(() =>
        {
            var i = index - _stepOffset;
            if (i < 0 || i >= Steps.Count)
            {
                return;
            }
            var step = Steps[i];
            step.Apply(state, detail);
            if (state == StepState.Running)
            {
                _progress.SetStage(step.Name);
            }
            var done = Steps.Count(s => s.IsDone);
            _progress.ReportOverall((double)done / Steps.Count, Steps.FirstOrDefault(s => s.IsRunning)?.Name);
        });

    private async Task FinishAsync(OperationResult result, string failureTitle, Action onSuccess)
    {
        // Step reports are posted; let them land before reading the steps' final states.
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        IsRunningSteps = false;
        switch (result.Outcome)
        {
            case OperationOutcome.Succeeded:
                onSuccess();
                break;
            case OperationOutcome.Failed:
                ShowFailure(failureTitle, result);
                break;
            case OperationOutcome.Cancelled:
                foreach (var step in Steps.Where(s => s.IsRunning))
                {
                    step.Apply(StepState.Failed, "Cancelled");
                }
                break;
        }
        ConfirmRestart = false;
        await RefreshAsync(refreshProtontricks: false);
    }

    private void ShowSuccess(string title, string message, IReadOnlyList<string> warnings)
    {
        SuccessTitle = title;
        SuccessMessage = message;
        HasSuccess = true;
        WarningsText = string.Join("\n", warnings);
        HasWarnings = warnings.Count > 0;
    }

    private void ShowFailure(string title, OperationResult result)
    {
        var error = result.Error ?? new InvalidOperationException(result.Friendly?.Message ?? title);
        (FailureTitle, FailureMessage) = DescribeFailure(title, error);
        _failureDetail = result.Friendly?.Detail ?? error.ToString();
        HasFailure = true;
    }

    private void ReportDownload(GeProtonRelease release, long done)
    {
        if (!IsDownloadingGe)
        {
            return;
        }
        if (release.Size > 0 && done >= release.Size)
        {
            GeFraction = null;
            GeProgressText = $"Unpacking {release.Tag}";
            _progress.SetStage($"Unpacking {release.Tag}");
            _progress.ReportOverall(null, GeProgressText);
            return;
        }
        GeFraction = release.Size > 0 ? (double)done / release.Size : null;
        GeProgressText = release.Size > 0
            ? $"{release.Tag}  {ProgressText.Bytes(done)} of {ProgressText.Bytes(release.Size)}"
            : $"{release.Tag}  {ProgressText.Bytes(done)}";
        _progress.SetStage($"Downloading {release.Tag}");
        _progress.ReportOverall(GeFraction, GeProgressText);
    }

    private async Task<long?> PrefixSizeAsync(SteamInstallation steam, long appId)
    {
        try
        {
            return await _disk.GetDirectorySizeAsync(ProtonPrefixService.CompatDataDir(steam, appId), CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? ManualRoot(SteamDiscovery discovery) =>
        discovery.Root is null ? discovery.FlatpakRoot ?? discovery.SnapRoot : null;

    // ---- Launch preferences -----------------------------------------------------------------

    private void LoadChoice(SteamProfileChoice? choice)
    {
        _savedChoice = choice;
        var c = choice ?? new SteamProfileChoice();
        _applying = true;
        try
        {
            AppName = c.AppName;
            LaunchMode = c.LaunchMode;
            SelectedRenderer = Renderers.FirstOrDefault(r => r.Variant == c.DxVariant) ?? Renderers[0];
            GameMode = c.GameMode;
            MangoHud = c.MangoHud;
            ProtonLog = c.ProtonLog;
            ExtraOptions = c.ExtraLaunchOptions ?? "";
            ExtraComponents = c.ExtraComponents;
            SelectedUser = null;
            SelectedTool = null;
            ConfirmRestart = false;
        }
        finally
        {
            _applying = false;
        }
    }

    private SteamProfileChoice BuildChoice()
    {
        var saved = _savedChoice ?? new SteamProfileChoice();
        return saved with
        {
            AppName = string.IsNullOrWhiteSpace(AppName) ? saved.AppName : AppName.Trim(),
            CompatToolInternalName = SelectedTool?.InternalName ?? saved.CompatToolInternalName,
            SteamUserId = SelectedUser?.Id3 ?? saved.SteamUserId,
            LaunchMode = LaunchMode,
            DxVariant = SelectedRenderer?.Variant ?? DxVariant.Auto,
            GameMode = GameMode,
            MangoHud = MangoHud,
            ProtonLog = ProtonLog,
            ExtraLaunchOptions = string.IsNullOrWhiteSpace(ExtraOptions) ? null : ExtraOptions.Trim(),
            ExtraComponents = ExtraComponents,
        };
    }

    /// <summary>A launch preference changed: show its effect now, save it shortly after.</summary>
    private void OnChoiceChanged()
    {
        if (_applying || _profileKey is null)
        {
            return;
        }
        UpdateLaunchLine();
        _saveTimer ??= CreateSaveTimer();
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private DispatcherTimer CreateSaveTimer()
    {
        var timer = new DispatcherTimer { Interval = SaveDelay };
        timer.Tick += (_, _) => FlushSave();
        return timer;
    }

    private void FlushSave()
    {
        if (_saveTimer is not { IsEnabled: true } || _profileKey is null)
        {
            return;
        }
        _saveTimer.Stop();
        var choice = BuildChoice();
        _savedChoice = choice;
        _guiSettings.Current.Steam[_profileKey] = choice;
        _ = SaveSettingsAsync();
    }

    private async Task SaveSettingsAsync()
    {
        try
        {
            await _guiSettings.SaveAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            FailureTitle = "Couldn't save your Steam choices";
            FailureMessage = e.Message;
            _failureDetail = e.ToString();
            HasFailure = true;
        }
    }

    partial void OnAppNameChanged(string value) => OnChoiceChanged();

    partial void OnLaunchModeChanged(SteamLaunchMode value) => OnChoiceChanged();

    partial void OnSelectedRendererChanged(RendererOption? value) => OnChoiceChanged();

    partial void OnGameModeChanged(bool value) => OnChoiceChanged();

    partial void OnMangoHudChanged(bool value) => OnChoiceChanged();

    partial void OnProtonLogChanged(bool value) => OnChoiceChanged();

    partial void OnExtraOptionsChanged(string value) => OnChoiceChanged();

    partial void OnConfirmRestartChanged(bool value) => UpdateActions();

    partial void OnExtraComponentsChanged(bool value)
    {
        OnChoiceChanged();
        UpdateComponents();
        if (IsManual && Preflight is { } pf && _settings.ActiveProfile is { } p && _lastInspection is { } inspection)
        {
            UpdateManual(p, pf, inspection);
        }
    }

    partial void OnSelectedToolChanged(CompatTool? value)
    {
        if (_applying)
        {
            return;
        }
        UpdateToolDetail();
        if (IsManual)
        {
            ManualProton = value?.DisplayName ?? "Proton Experimental";
        }
        OnChoiceChanged();
    }

    partial void OnSelectedUserChanged(SteamUser? value)
    {
        if (_applying || value is null)
        {
            return;
        }
        OnChoiceChanged();
        // The shortcut belongs to an account, so the current setup depends on which one.
        _ = RefreshAsync(refreshProtontricks: false);
    }

    private static void Sync<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        if (target.SequenceEqual(source))
        {
            return;
        }
        target.Clear();
        foreach (var item in source)
        {
            target.Add(item);
        }
    }

    /// <summary>Reports on the thread that reports, unlike <see cref="Progress{T}"/>.</summary>
    private sealed class SyncProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    private int _checkGeneration;
    private int _stepOffset;
    private bool _applying;
    private string? _profileKey;
    private string? _preferredTool;

    /// <summary>The Proton prefix's size from the last check, for the remove dialog.</summary>
    private long? _prefixBytes;
    private string _failureDetail = "";
    private SteamProfileChoice? _savedChoice;
    private Inspection? _lastInspection;
    private LaunchHost? _host;
    private DispatcherTimer? _saveTimer;
    private readonly SettingsService _settings;
    private readonly GuiSettingsService _guiSettings;
    private readonly OperationRunner _runner;
    private readonly ProgressTracker _progress;
    private readonly SteamPreflightService _preflight;
    private readonly SteamIntegrationService _integration;
    private readonly CompatToolCatalog _catalog;
    private readonly ShortcutsVdfService _shortcuts;
    private readonly ProtontricksService _protontricks;
    private readonly ProtonDownloadService _protonDownload;
    private readonly DiskInfoService _disk;
    private readonly GameProcessService _gameProcess;
    private readonly IDialogService _dialogs;
    private readonly NavigationService _navigation;
    private readonly ActivityLog _activityLog;
}
