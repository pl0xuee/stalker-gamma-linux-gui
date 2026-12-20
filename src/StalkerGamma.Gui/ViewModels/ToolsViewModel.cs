using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Maintenance;

namespace StalkerGamma.Gui.ViewModels;

/// <summary>
/// The Tools page: one card per area (verify, backups, disk space, offline archive, game fixes),
/// each a view model of its own below. They share <see cref="ToolsContext"/> for the services,
/// what may run now and the progress shown at the top of the page.
/// </summary>
public sealed partial class ToolsViewModel : ViewModelBase, IPageViewModel
{
    public const string VerifySection = "verify";
    public const string BackupsSection = "backups";
    public const string DiskSection = "disk";
    public const string ArchiveSection = "archive";
    public const string FixesSection = "fixes";

    /// <summary>The tools work on an existing install, so without one the page points to Install.</summary>
    [ObservableProperty]
    public partial bool HasInstall { get; private set; }

    public ToolsViewModel(
        SettingsService settings,
        InstallStateService installState,
        NavigationService navigation,
        OperationRunner runner,
        ProgressTracker tracker,
        GameProcessService game,
        GuiSettingsService guiSettings,
        IDialogService dialogs,
        LogService log,
        ResumeService resume,
        DiskInfoService disk,
        GammaOperations operations,
        AnomalyService anomaly,
        GammaHealthService health,
        IBackupService backups,
        CachePruneService prune
    )
    {
        _installState = installState;
        _navigation = navigation;
        Context = new ToolsContext(settings, installState, navigation, runner, tracker, game, guiSettings, dialogs, log, resume, disk, operations);
        Verify = new VerifyToolsViewModel(Context, anomaly, health);
        Backups = new BackupToolsViewModel(Context, backups);
        Disk = new DiskToolsViewModel(Context, prune);
        Archive = new OfflineArchiveViewModel(Context);
        Fixes = new GameFixesViewModel(Context, anomaly);
        installState.Changed += Update;
        Update();
    }

    public ToolsContext Context { get; }

    public VerifyToolsViewModel Verify { get; }

    public BackupToolsViewModel Backups { get; }

    public DiskToolsViewModel Disk { get; }

    public OfflineArchiveViewModel Archive { get; }

    public GameFixesViewModel Fixes { get; }

    /// <summary>Asks the view to bring a section's card into view; the argument is one of the *Section names.</summary>
    public event Action<string>? SectionRequested;

    public async Task OnNavigatedToAsync(string? section)
    {
        _installState.Refresh();
        if (section is not null)
        {
            SectionRequested?.Invoke(section);
        }
        if (!HasInstall)
        {
            return;
        }
        await Task.WhenAll(Backups.LoadAsync(), Disk.MeasureAsync());
    }

    private void Update()
    {
        HasInstall = _installState.Current.GammaInstalled;
        Context.NotifyStateChanged();
    }

    [RelayCommand]
    private void OpenInstall() => _navigation.Navigate(PageKey.Install);

    private readonly InstallStateService _installState;
    private readonly NavigationService _navigation;
}

/// <summary>What the page shows after a tool finishes: a callout's severity, title and message.</summary>
/// <param name="HasDetails">The log has more, so the callout offers "Show details".</param>
public sealed record ToolMessage(CalloutSeverity Severity, string Title, string? Message = null, bool HasDetails = false)
{
    public static ToolMessage Success(string title, string? message = null) => new(CalloutSeverity.Success, title, message);

    public static ToolMessage Info(string title, string? message = null) => new(CalloutSeverity.Info, title, message);

    public static ToolMessage Warning(string title, string? message = null) => new(CalloutSeverity.Warning, title, message);

    public static ToolMessage Danger(string title, string? message, bool hasDetails = true) => new(CalloutSeverity.Danger, title, message, hasDetails);
}

/// <summary>
/// An install or update that didn't finish, and the page that resumes or discards it: Install
/// for an install, Updates for an update.
/// </summary>
public sealed record UnfinishedRun(PageKey Page, string What, string PageName)
{
    public static UnfinishedRun For(PendingResume pending) =>
        pending.Command == ResumeService.UpdateApplyCommand
            ? new(PageKey.Updates, "An update", "Updates")
            : new(PageKey.Install, "An install", "Install");

    public string GoText => $"Go to {PageName}";

    public string ResumeFirst => $"Resume or discard it on the {PageName} page first";
}

/// <summary>Why a tool can't run right now, worded for its disabled button's tooltip.</summary>
public static class ToolGuards
{
    public const string CloseGame = "Close the game first.";
    public const string CloseGameAndMo2 = "Close the game and Mod Organizer first.";

    /// <summary>For tools that only read the install, such as verifying or backing up.</summary>
    public static string? Reading(bool hasProfile, bool busy, bool gameRunning) =>
        !hasProfile ? Strings.NoActiveProfile
        : busy ? Strings.FinishRunningOperation
        : gameRunning ? CloseGame
        : null;

    /// <summary>
    /// For tools that change the install. Mod Organizer counts too: it rewrites its ini and the
    /// mod list when it closes, undoing what was changed under it.
    /// </summary>
    public static string? Changing(bool hasProfile, bool busy, bool gameRunning, bool mo2Running) =>
        !hasProfile ? Strings.NoActiveProfile
        : busy ? Strings.FinishRunningOperation
        : gameRunning || mo2Running ? CloseGameAndMo2
        : null;

    /// <summary>
    /// A failure worded for a tool. The general wording talks about pressing Resume, which only
    /// installs have, so the kinds that say it are reworded here.
    /// </summary>
    /// <param name="title">The headline when the error has no better one, e.g. "Anomaly couldn't be verified".</param>
    public static ToolMessage Failure(string title, UserFacingError? error)
    {
        if (error is null)
        {
            return ToolMessage.Danger(title, "It stopped without an error message.");
        }
        var message = error.Kind switch
        {
            FailureKind.DiskFull => "There isn't enough free space to finish. Free up space on that drive, then try again.",
            FailureKind.Permission =>
                "A folder the app needs belongs to another user, often root after running something with sudo. Make sure your Anomaly, GAMMA and cache folders belong to you, then try again.",
            FailureKind.Network or FailureKind.Dns => "The GAMMA servers couldn't be reached. Check that you're online, then try again.",
            FailureKind.Cloudflare =>
                "ModDB wants to confirm a real browser is downloading. Open Settings > Network to add a browser session or a download server, then try again.",
            _ => error.Message,
        };
        return ToolMessage.Danger(error.Kind == FailureKind.Unknown ? title : error.Title, message);
    }
}

/// <summary>
/// Progress of a tool the app runs itself, shaped like what ProgressPanel shows. Workers post
/// snapshots from any thread; only the latest is applied, once per UI frame at most.
/// </summary>
public sealed partial class ToolProgress : ObservableObject
{
    private static readonly TimeSpan EstimateAfter = TimeSpan.FromSeconds(3);

    internal ToolProgress(ProgressTracker tracker) => _tracker = tracker;

    [ObservableProperty]
    public partial string Eyebrow { get; private set; } = "";

    [ObservableProperty]
    public partial string Stage { get; private set; } = "";

    [ObservableProperty]
    public partial double? Fraction { get; private set; }

    [ObservableProperty]
    public partial int Completed { get; private set; }

    [ObservableProperty]
    public partial int Total { get; private set; }

    [ObservableProperty]
    public partial string ItemsLabel { get; private set; } = "";

    [ObservableProperty]
    public partial long BytesDone { get; private set; }

    [ObservableProperty]
    public partial long BytesTotal { get; private set; }

    [ObservableProperty]
    public partial double BytesPerSecond { get; private set; }

    [ObservableProperty]
    public partial TimeSpan? Remaining { get; private set; }

    [ObservableProperty]
    public partial string? CurrentItem { get; private set; }

    /// <summary>Resets for a new run. UI thread.</summary>
    internal void Begin(string eyebrow, string stage, string itemsLabel)
    {
        Interlocked.Increment(ref _generation);
        _clock.Restart();
        Eyebrow = eyebrow;
        Stage = stage;
        ItemsLabel = itemsLabel;
        Fraction = null;
        Completed = 0;
        Total = 0;
        BytesDone = 0;
        BytesTotal = 0;
        BytesPerSecond = 0;
        Remaining = null;
        CurrentItem = null;
    }

    /// <summary>Copies the stage to the shell's status bar, which shows it on other pages. UI thread.</summary>
    internal void Mirror() => _tracker.SetStage(Stage);

    /// <summary>Ignores posts still on their way from the run that just ended. UI thread.</summary>
    internal void End()
    {
        Interlocked.Increment(ref _generation);
        _clock.Stop();
    }

    /// <summary>From any thread.</summary>
    internal void Post(ProgressSnapshot snapshot)
    {
        Volatile.Write(ref _pending, new Pending(Volatile.Read(ref _generation), snapshot));
        if (Interlocked.Exchange(ref _scheduled, 1) == 0)
        {
            Dispatcher.UIThread.Post(Apply, DispatcherPriority.Background);
        }
    }

    private void Apply()
    {
        Interlocked.Exchange(ref _scheduled, 0);
        if (Interlocked.Exchange(ref _pending, null) is not { } pending || pending.Generation != Volatile.Read(ref _generation))
        {
            return;
        }
        var s = pending.Snapshot;
        if (s.Stage is { } stage)
        {
            Stage = stage;
        }
        Fraction = s.Fraction;
        Completed = s.Completed;
        Total = s.Total;
        BytesDone = s.BytesDone;
        BytesTotal = s.BytesTotal;
        CurrentItem = s.CurrentItem;
        var elapsed = _clock.Elapsed;
        BytesPerSecond = s.BytesDone > 0 && elapsed > EstimateAfter ? s.BytesDone / elapsed.TotalSeconds : 0;
        Remaining = s.Fraction is > 0.01 and < 1 && elapsed > EstimateAfter
            ? TimeSpan.FromSeconds(elapsed.TotalSeconds * (1 - s.Fraction.Value) / s.Fraction.Value)
            : null;
        _tracker.SetStage(Stage);
        _tracker.ReportOverall(Fraction, null);
    }

    private readonly ProgressTracker _tracker;
    private readonly Stopwatch _clock = new();
    private Pending? _pending;
    private int _scheduled;
    private int _generation;

    private sealed record Pending(int Generation, ProgressSnapshot Snapshot);
}

/// <param name="Stage">A new stage title, or null to keep the current one.</param>
internal sealed record ProgressSnapshot(
    double? Fraction,
    int Completed = 0,
    int Total = 0,
    long BytesDone = 0,
    long BytesTotal = 0,
    string? CurrentItem = null,
    string? Stage = null
);

/// <summary>
/// What the Tools cards share: the services, what may run now, and the one run at a time with
/// its progress at the top of the page.
/// </summary>
public sealed partial class ToolsContext : ObservableObject
{
    internal ToolsContext(
        SettingsService settings,
        InstallStateService installState,
        NavigationService navigation,
        OperationRunner runner,
        ProgressTracker tracker,
        GameProcessService game,
        GuiSettingsService guiSettings,
        IDialogService dialogs,
        LogService log,
        ResumeService resume,
        DiskInfoService disk,
        GammaOperations operations
    )
    {
        Settings = settings;
        InstallState = installState;
        Navigation = navigation;
        Runner = runner;
        Tracker = tracker;
        Game = game;
        GuiSettings = guiSettings;
        Dialogs = dialogs;
        Log = log;
        Resume = resume;
        Disk = disk;
        Operations = operations;
        Progress = new ToolProgress(tracker);
        runner.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OperationRunner.IsBusy))
            {
                NotifyStateChanged();
            }
        };
        game.Changed += NotifyStateChanged;
        settings.ActiveProfileChanged += NotifyStateChanged;
    }

    internal SettingsService Settings { get; }
    internal InstallStateService InstallState { get; }
    internal NavigationService Navigation { get; }
    internal OperationRunner Runner { get; }
    public ProgressTracker Tracker { get; }
    internal GameProcessService Game { get; }
    internal GuiSettingsService GuiSettings { get; }
    internal IDialogService Dialogs { get; }
    internal LogService Log { get; }
    internal ResumeService Resume { get; }
    internal DiskInfoService Disk { get; }
    internal GammaOperations Operations { get; }

    public ToolProgress Progress { get; }

    /// <summary>
    /// A tool on this page has run long enough to show its progress card. Tools that finish
    /// within <see cref="ProgressDelay"/> only show their result, so the page doesn't flicker.
    /// </summary>
    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    /// <summary>The section whose tool runs or ran last, one of the ToolsViewModel *Section names.</summary>
    [ObservableProperty]
    public partial string? ActiveSection { get; private set; }

    /// <summary>The running tool is an install, whose per-mod progress comes from the engine.</summary>
    [ObservableProperty]
    public partial bool ShowsEngineProgress { get; private set; }

    [ObservableProperty]
    public partial string EngineEyebrow { get; private set; } = "";

    /// <summary>Raised when anything that decides whether a tool may run changes. UI thread.</summary>
    public event Action? StateChanged;

    /// <summary>The player asked for the log behind a failure.</summary>
    public event Action? DetailsRequested;

    internal CliProfile? Profile => Settings.ActiveProfile;

    internal string? ReadingBlock => ToolGuards.Reading(Profile is not null, Runner.IsBusy, Game.IsGameRunning);

    internal string? ChangingBlock => ToolGuards.Changing(Profile is not null, Runner.IsBusy, Game.IsGameRunning, Game.IsMo2Running);

    internal void NotifyStateChanged() => StateChanged?.Invoke();

    [RelayCommand]
    private void ShowDetails() => DetailsRequested?.Invoke();

    [RelayCommand]
    private void OpenPage(PageKey page) => Navigation.Navigate(page);

    /// <summary>The active profile's unfinished install or update, if there is one.</summary>
    internal UnfinishedRun? Unfinished =>
        Profile is { } p && Resume.Find(p.Gamma) is { } pending ? UnfinishedRun.For(pending) : null;

    [RelayCommand]
    private void Cancel() => Runner.Cancel();

    internal static readonly TimeSpan ProgressDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>Runs a tool the app does itself, showing <see cref="Progress"/> at the top of the page.</summary>
    internal Task<OperationResult> RunAsync(
        string section,
        string name,
        string eyebrow,
        string stage,
        string itemsLabel,
        Func<IServiceProvider, CancellationToken, Task> work,
        bool usesEngine = false
    )
    {
        Progress.Begin(eyebrow, stage, itemsLabel);
        return RunCoreAsync(section, name, work, usesEngine, engineProgress: false, useAnomalyMirror: false, Progress.Mirror);
    }

    /// <summary>Runs an install, showing the engine's progress and the per-mod grid at the top of the page.</summary>
    internal Task<OperationResult> RunInstallAsync(
        string section,
        string name,
        string eyebrow,
        Func<IServiceProvider, CancellationToken, Task> work,
        bool useAnomalyMirror
    )
    {
        EngineEyebrow = eyebrow;
        return RunCoreAsync(section, name, work, usesEngine: true, engineProgress: true, useAnomalyMirror, afterStart: null);
    }

    private async Task<OperationResult> RunCoreAsync(
        string section,
        string name,
        Func<IServiceProvider, CancellationToken, Task> work,
        bool usesEngine,
        bool engineProgress,
        bool useAnomalyMirror,
        Action? afterStart
    )
    {
        ActiveSection = section;
        ShowsEngineProgress = engineProgress;
        try
        {
            var run = Runner.RunAsync(name, work, OperationKind.Maintenance, usesEngine: usesEngine, useAnomalyMirror: useAnomalyMirror);
            // The runner has started (and the tracker reset) by the time it first yields.
            afterStart?.Invoke();
            if (engineProgress || await Task.WhenAny(run, Task.Delay(ProgressDelay)) != run)
            {
                IsRunning = true;
            }
            return await run;
        }
        finally
        {
            Progress.End();
            IsRunning = false;
            ShowsEngineProgress = false;
            Disk.InvalidateSizes();
        }
    }

    /// <summary>A path with the home folder written as ~.</summary>
    internal static string Display(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length > 1 && (path == home || path.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            ? "~" + path[home.Length..]
            : path;
    }

    internal static string Count(int n, string singular, string plural) =>
        n == 1 ? $"1 {singular}" : $"{n.ToString("N0", CultureInfo.InvariantCulture)} {plural}";

    /// <summary>"18 Dec 2026, 14:30" in local time.</summary>
    internal static string When(DateTimeOffset time) => DateFormat.DateAndTime(time);
}

/// <summary>A section whose commands depend on what may run now.</summary>
public abstract partial class ToolSectionViewModel : ObservableObject
{
    protected ToolSectionViewModel(ToolsContext context)
    {
        Context = context;
        context.StateChanged += () =>
        {
            OnStateChanged();
            foreach (var command in Commands)
            {
                command.NotifyCanExecuteChanged();
            }
        };
    }

    public ToolsContext Context { get; }

    /// <summary>Commands whose CanExecute reads the shared state.</summary>
    protected abstract IEnumerable<IRelayCommand> Commands { get; }

    /// <summary>Raises PropertyChanged for the tooltips that explain disabled buttons.</summary>
    protected virtual void OnStateChanged() { }
}

/// <summary>A line in a list of files on the page: the name and a short status.</summary>
public sealed record ToolFileRow(string Name, string Status, CalloutSeverity Severity = CalloutSeverity.Danger)
{
    public bool IsWarning => Severity == CalloutSeverity.Warning;
}

/// <summary>One area a GAMMA check looked at, with what it found.</summary>
public sealed record HealthRow(
    StatusState State,
    string Title,
    string Detail,
    IReadOnlyList<string> Items,
    bool CanFix = false
)
{
    public bool HasItems => Items.Count > 0;
}

/// <summary>The VERIFY card: Anomaly's files against its checksums, and GAMMA's health.</summary>
public sealed partial class VerifyToolsViewModel : ToolSectionViewModel
{
    /// <summary>Failed files listed on the page; the rest are in the log.</summary>
    internal const int ListedFiles = 200;

    internal VerifyToolsViewModel(ToolsContext context, AnomalyService anomaly, GammaHealthService health)
        : base(context)
    {
        _anomaly = anomaly;
        _health = health;
    }

    protected override IEnumerable<IRelayCommand> Commands =>
        [VerifyAnomalyCommand, ReinstallAnomalyCommand, VerifyGammaCommand, RepairCommand, FixGamePathCommand];

    protected override void OnStateChanged()
    {
        OnPropertyChanged(nameof(ReadingBlock));
        OnPropertyChanged(nameof(ChangingBlock));
    }

    public string? ReadingBlock => Context.ReadingBlock;

    public string? ChangingBlock => Context.ChangingBlock;

    [ObservableProperty]
    public partial ToolMessage? AnomalyResult { get; private set; }

    /// <summary>Corrupt, missing and unreadable files from the last check.</summary>
    public ObservableCollection<ToolFileRow> AnomalyFailures { get; } = [];

    [ObservableProperty]
    public partial string? AnomalyFailuresHeader { get; private set; }

    [ObservableProperty]
    public partial string? AnomalyFailuresMore { get; private set; }

    /// <summary>Corrupt or missing files, or a missing checksum list, that reinstalling Anomaly replaces.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReinstallAnomalyCommand))]
    public partial bool CanReinstallAnomaly { get; private set; }

    [ObservableProperty]
    public partial ToolMessage? GammaResult { get; private set; }

    public ObservableCollection<HealthRow> HealthRows { get; } = [];

    [ObservableProperty]
    public partial bool HasHealthRows { get; private set; }

    /// <summary>The repair waits for this unfinished run; the result offers its page.</summary>
    [ObservableProperty]
    public partial UnfinishedRun? RepairBlockedBy { get; private set; }

    partial void OnGammaResultChanged(ToolMessage? value) => RepairBlockedBy = null;

    /// <summary>The last check found mods, archives or programs that a repair puts back.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RepairCommand))]
    public partial bool CanRepair { get; private set; }

    private bool CanRead() => Context.ReadingBlock is null;

    private bool CanChange() => Context.ChangingBlock is null;

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task VerifyAnomalyAsync()
    {
        if (Context.Profile is not { } p)
        {
            return;
        }
        AnomalyResult = null;
        ClearAnomalyFailures();
        AnomalyCheckResult? check = null;
        var result = await Context.RunAsync(
            ToolsViewModel.VerifySection,
            "Verify Anomaly",
            "VERIFYING",
            "Checking Anomaly's files",
            "files",
            async (_, ct) =>
            {
                check = await _anomaly.CheckAsync(
                    p.Anomaly,
                    p.Gamma,
                    p.StalkerGammaRepoBranch,
                    fraction => Context.Progress.Post(new ProgressSnapshot(fraction)),
                    ct
                );
            }
        );

        if (result.Outcome == OperationOutcome.Cancelled)
        {
            AnomalyResult = ToolMessage.Info("Check cancelled", "No files were changed.");
            return;
        }
        if (result.Outcome == OperationOutcome.Failed || check is null)
        {
            AnomalyResult = ToolGuards.Failure("Anomaly couldn't be verified", result.Friendly);
            CanReinstallAnomaly =
                result.Error is { } error && NetworkErrors.Flatten(error).OfType<AnomalyChecksumsMissingException>().Any();
            return;
        }
        ShowAnomalyResult(check);
    }

    private void ShowAnomalyResult(AnomalyCheckResult check)
    {
        foreach (var warning in check.Warnings)
        {
            Context.Log.Append(warning);
        }
        foreach (var file in check.Failures)
        {
            Context.Log.AppendFileOnly($"{file.Status}: {file.FullPath}{(file.Error is null ? "" : $" ({file.Error})")}");
        }

        var summary = AnomalyService.Summarize(check);
        var warnings = check.Warnings.Count > 0 ? " " + string.Join(" ", check.Warnings) : "";
        if (check.Passed)
        {
            AnomalyResult = check.Warnings.Count > 0
                ? ToolMessage.Warning(summary, warnings.Trim())
                : ToolMessage.Success(summary, "Anomaly's files are as they should be.");
            return;
        }

        AnomalyResult = ToolMessage.Danger(summary, AnomalyService.NextStep(check) + warnings, hasDetails: false);
        foreach (var file in check.Failures.Take(ListedFiles))
        {
            AnomalyFailures.Add(
                new ToolFileRow(
                    file.RelativePath,
                    file.Status switch
                    {
                        ChecksumStatus.Missing => "MISSING",
                        ChecksumStatus.Unreadable => "UNREADABLE",
                        _ => "CORRUPT",
                    },
                    file.Status == ChecksumStatus.Unreadable ? CalloutSeverity.Warning : CalloutSeverity.Danger
                )
            );
        }
        AnomalyFailuresHeader = check.FailedCount == 1 ? "Show the failed file" : $"Show the {ToolsContext.Count(check.FailedCount, "file", "files")} that failed";
        AnomalyFailuresMore = check.FailedCount > ListedFiles
            ? $"And {(check.FailedCount - ListedFiles).ToString("N0", CultureInfo.InvariantCulture)} more, listed in the log file."
            : null;
        CanReinstallAnomaly = check.Corrupt.Count + check.Missing.Count > 0;
    }

    private void ClearAnomalyFailures()
    {
        AnomalyFailures.Clear();
        AnomalyFailuresHeader = null;
        AnomalyFailuresMore = null;
        CanReinstallAnomaly = false;
    }

    private bool CanReinstall() => CanReinstallAnomaly && CanChange();

    [RelayCommand(CanExecute = nameof(CanReinstall))]
    private async Task ReinstallAnomalyAsync()
    {
        if (Context.Profile is not { } p)
        {
            return;
        }
        var confirmed = await Context.Dialogs.ConfirmAsync(
            "Reinstall Anomaly?",
            "Downloads Anomaly again, unless it's still in the download cache, and replaces its files. GAMMA's own files are put back afterwards and your saves aren't touched.",
            "Reinstall Anomaly"
        );
        if (!confirmed)
        {
            return;
        }
        var useMirror = Context.GuiSettings.Current.LastInstallOptions?.UseAnomalyMirror ?? false;
        var result = await Context.RunInstallAsync(
            ToolsViewModel.VerifySection,
            "Reinstall Anomaly",
            "REINSTALLING",
            (sp, ct) => Context.Operations.InstallAnomalyAsync(sp, p, useMirror, ct),
            useMirror
        );
        switch (result.Outcome)
        {
            case OperationOutcome.Succeeded:
                ClearAnomalyFailures();
                AnomalyResult = ToolMessage.Success("Anomaly was reinstalled", "Verify its files again to confirm everything is in place.");
                break;
            case OperationOutcome.Cancelled:
                AnomalyResult = ToolMessage.Warning(
                    "Reinstall cancelled",
                    "Anomaly may be only partly replaced. Reinstall it again before you play."
                );
                break;
            default:
                AnomalyResult = ToolGuards.Failure("Anomaly couldn't be reinstalled", result.Friendly);
                break;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task VerifyGammaAsync()
    {
        if (Context.Profile is not { } p)
        {
            return;
        }
        GammaResult = null;
        SetHealthRows([]);
        CanRepair = false;
        GammaHealthReport? report = null;
        var result = await Context.RunAsync(
            ToolsViewModel.VerifySection,
            "Verify GAMMA",
            "VERIFYING",
            "Checking GAMMA",
            "archives",
            async (_, ct) =>
            {
                report = await _health.CheckAsync(
                    p,
                    progress =>
                        Context.Progress.Post(
                            new ProgressSnapshot(
                                progress.BytesTotal > 0 ? (double)progress.BytesDone / progress.BytesTotal : null,
                                progress.ArchivesDone,
                                progress.ArchivesTotal,
                                progress.BytesDone,
                                progress.BytesTotal,
                                progress.CurrentItem,
                                "Checking the download cache"
                            )
                        ),
                    ct
                );
            }
        );

        if (result.Outcome == OperationOutcome.Cancelled)
        {
            GammaResult = ToolMessage.Info("Check cancelled", "Nothing was changed.");
            return;
        }
        if (result.Outcome == OperationOutcome.Failed || report is null)
        {
            GammaResult = ToolGuards.Failure("GAMMA couldn't be checked", result.Friendly);
            return;
        }
        ShowHealth(report);
    }

    private void ShowHealth(GammaHealthReport report)
    {
        _report = report;
        SetHealthRows(BuildHealthRows(report));
        CanRepair = report.MissingModFolders.Count > 0 || report.DamagedArchives.Count > 0 || report.ProgramsMissing;
        foreach (var warning in report.Warnings)
        {
            Context.Log.Append(warning);
        }

        if (report.Healthy)
        {
            GammaResult = report.Warnings.Count > 0
                ? ToolMessage.Warning("No problems found, but not everything could be checked", string.Join(" ", report.Warnings))
                : ToolMessage.Success("GAMMA looks healthy", "Every enabled mod is installed and the download cache isn't damaged.");
            return;
        }
        var problems = ToolsContext.Count(report.ProblemCount, "problem", "problems");
        GammaResult = ToolMessage.Danger(
            $"Found {problems}",
            CanRepair
                ? "Repair downloads what's damaged and puts back what's missing. Your saves aren't touched."
                : "Press Fix to point Mod Organizer at your Anomaly folder.",
            hasDetails: false
        );
    }

    /// <summary>The four areas a check covers, in the order the player would fix them.</summary>
    internal static List<HealthRow> BuildHealthRows(GammaHealthReport r)
    {
        var rows = new List<HealthRow>();
        var mods = ToolsContext.Count(r.EnabledMods, "enabled mod", "enabled mods");
        rows.Add(
            r.EnabledMods == 0 && r.MissingModFolders.Count == 0
                ? new HealthRow(StatusState.Warning, "Mods", "The mod list couldn't be read, so installed mods weren't checked.", [])
                : r.MissingModFolders.Count == 0
                    ? new HealthRow(StatusState.Ok, "Mods", $"All {mods} are installed.", [])
                    : new HealthRow(
                        StatusState.Failed,
                        "Mods",
                        $"{r.MissingModFolders.Count.ToString("N0", CultureInfo.InvariantCulture)} of {mods} {(r.MissingModFolders.Count == 1 ? "isn't" : "aren't")} in the mods folder.",
                        r.MissingModFolders
                    )
        );

        var notCached = r.ArchivesNotCached > 0
            ? $" {ToolsContext.Count(r.ArchivesNotCached, "archive isn't", "archives aren't")} in the cache and will download when needed."
            : "";
        rows.Add(
            r.ArchivesChecked == 0 && r.ArchivesNotCached == 0
                ? new HealthRow(StatusState.Warning, "Download cache", "The addon list from the last install is missing, so the cache wasn't checked.", [])
                : r.DamagedArchives.Count == 0
                    ? new HealthRow(StatusState.Ok, "Download cache", $"{ToolsContext.Count(r.ArchivesChecked, "archive matches its", "archives match their")} ModDB checksum.{notCached}", [])
                    : new HealthRow(
                        StatusState.Failed,
                        "Download cache",
                        $"{r.DamagedArchives.Count.ToString("N0", CultureInfo.InvariantCulture)} of {ToolsContext.Count(r.ArchivesChecked, "archive", "archives")} {(r.DamagedArchives.Count == 1 ? "is" : "are")} damaged.{notCached}",
                        r.DamagedArchives.Select(a => a.Name).ToList()
                    )
        );

        rows.Add(
            !r.IniFound
                ? new HealthRow(StatusState.Warning, "Mod Organizer game folder", "ModOrganizer.ini is missing. Mod Organizer asks for the game folder when it starts.", [])
                : r.GamePathWrong
                    ? new HealthRow(
                        StatusState.Failed,
                        "Mod Organizer game folder",
                        r.GamePath is null
                            ? "Mod Organizer has no game folder set."
                            : $"Mod Organizer points at {ToolsContext.Display(GammaHealthService.ToDisplayPath(r.GamePath))} instead of your Anomaly folder.",
                        [],
                        CanFix: true
                    )
                    : new HealthRow(StatusState.Ok, "Mod Organizer game folder", "Points at your Anomaly folder.", [])
        );

        var missingPrograms = new List<string>();
        if (!r.Mo2ExeFound)
        {
            missingPrograms.Add("ModOrganizer.exe in the GAMMA folder");
        }
        if (!r.AnomalyExeFound)
        {
            missingPrograms.Add($"{GammaHealthService.AnomalyExe} in Anomaly's bin folder");
        }
        rows.Add(
            missingPrograms.Count == 0
                ? new HealthRow(StatusState.Ok, "Programs", $"Mod Organizer and {GammaHealthService.AnomalyExe} are in place.", [])
                : new HealthRow(
                    StatusState.Failed,
                    "Programs",
                    missingPrograms.Count == 1 ? $"{missingPrograms[0]} is missing." : $"{missingPrograms[0]} and {missingPrograms[1]} are missing.",
                    []
                )
        );
        return rows;
    }

    private void SetHealthRows(IEnumerable<HealthRow> rows)
    {
        HealthRows.Clear();
        foreach (var row in rows)
        {
            HealthRows.Add(row);
        }
        HasHealthRows = HealthRows.Count > 0;
    }

    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task FixGamePathAsync()
    {
        if (Context.Profile is not { } p || _report is not { } report)
        {
            return;
        }
        var result = await Context.RunAsync(
            ToolsViewModel.VerifySection,
            "Fix Mod Organizer's game folder",
            "REPAIRING",
            "Pointing Mod Organizer at Anomaly",
            "",
            (_, ct) => _health.FixGamePathAsync(p, ct)
        );
        if (result.Outcome != OperationOutcome.Succeeded)
        {
            GammaResult = ToolGuards.Failure("Mod Organizer's game folder couldn't be changed", result.Friendly);
            return;
        }
        ShowHealth(report with { GamePath = report.ExpectedGamePath });
        if (report.ProblemCount == 1)
        {
            GammaResult = ToolMessage.Success("Mod Organizer points at Anomaly again", "Every other check passed.");
        }
    }

    private bool CanRunRepair() => CanRepair && CanChange();

    [RelayCommand(CanExecute = nameof(CanRunRepair))]
    private async Task RepairAsync()
    {
        if (Context.Profile is not { } p || _report is not { } report)
        {
            return;
        }
        if (Context.Unfinished is { } unfinished)
        {
            GammaResult = ToolMessage.Warning($"{unfinished.What} didn't finish", $"{unfinished.ResumeFirst}, then run the repair.");
            RepairBlockedBy = unfinished;
            return;
        }

        var archives = report.DamagedArchives;
        var parts = new List<string>();
        if (archives.Count > 0)
        {
            var names = string.Join(", ", archives.Take(8).Select(a => a.Name));
            parts.Add(
                $"These damaged archives are deleted and downloaded again: {names}{(archives.Count > 8 ? $" and {archives.Count - 8} more" : "")}."
            );
        }
        parts.Add(
            report.NeedsFullExtract
                ? "Then GAMMA is installed again over the current install, extracting every addon. This can take a while."
                : "Then GAMMA is installed again over the current install, extracting only what was downloaded."
        );
        parts.Add("Your saves aren't touched.");
        var confirmed = await Context.Dialogs.ConfirmAsync("Repair GAMMA?", string.Join(" ", parts), "Repair GAMMA");
        if (!confirmed)
        {
            return;
        }

        var last = Context.GuiSettings.Current.LastInstallOptions;
        var options = (last ?? DefaultInstallOptions) with
        {
            SkipExtractOnHashMatch = !report.NeedsFullExtract,
            Offline = false,
            ModPackMakerPath = last?.Offline == true ? null : last?.ModPackMakerPath,
            ModListPath = last?.Offline == true ? null : last?.ModListPath,
        };
        var result = await Context.RunInstallAsync(
            ToolsViewModel.VerifySection,
            "Repair GAMMA",
            "REPAIRING",
            async (sp, ct) =>
            {
                _health.DeleteArchives(archives);
                await Context.Operations.FullInstallAsync(sp, p, options, resume: false, ct);
            },
            options.UseAnomalyMirror
        );
        switch (result.Outcome)
        {
            case OperationOutcome.Succeeded:
                SetHealthRows([]);
                CanRepair = false;
                _report = null;
                GammaResult = ToolMessage.Success("GAMMA was repaired", "Verify GAMMA again to confirm everything is in place.");
                break;
            case OperationOutcome.Cancelled:
                GammaResult = ToolMessage.Warning(
                    "Repair cancelled",
                    "GAMMA may be only partly installed. Resume the install on the Install page before you play."
                );
                break;
            default:
                GammaResult = result.Friendly is { } f
                    ? ToolMessage.Danger(f.Kind == FailureKind.Unknown ? "The repair didn't finish" : f.Title, f.Message)
                    : ToolGuards.Failure("The repair didn't finish", null);
                break;
        }
    }

    internal static readonly InstallRunOptions DefaultInstallOptions = new(
        Minimal: false,
        SkipGithubDownloads: false,
        SkipExtractOnHashMatch: true,
        PreserveUserLtx: true,
        PreserveMcm: true,
        UseAnomalyMirror: false,
        UseGitRepoMirror: false,
        AutoRetry: true,
        ModPackMakerPath: null,
        ModListPath: null,
        Offline: false,
        DownloadThreads: null
    );

    private readonly AnomalyService _anomaly;
    private readonly GammaHealthService _health;
    private GammaHealthReport? _report;
}

/// <summary>A backup in the list on the page.</summary>
public sealed record BackupRow(BackupInfo Info)
{
    public string Date => ToolsContext.When(Info.CreatedUtc);

    public string Reason => Info.Reason.ToUpperInvariant();

    public bool IsBeforeUpdate => Info.Reason == BackupService.BeforeUpdateReason;

    public bool IsBeforeRestore => Info.Reason == BackupService.BeforeRestoreReason;

    public string Saves => ToolsContext.Count(Info.SaveCount, "save", "saves");

    public string Size => DiskInfoService.FormatBytes(Info.SizeBytes);

    public string? Commit => Info.GammaCommit;

    public string FileName => Path.GetFileName(Info.Path);
}

/// <summary>The BACKUPS card: zips of the player's saves and settings, and restoring one.</summary>
public sealed partial class BackupToolsViewModel : ToolSectionViewModel
{
    public const int MinKeep = 1;
    public const int MaxKeep = 100;

    internal BackupToolsViewModel(ToolsContext context, IBackupService backups)
        : base(context)
    {
        _backups = backups;
        _keep = Math.Clamp(context.GuiSettings.Current.BackupKeep, MinKeep, MaxKeep);
        context.GuiSettings.Changed += () =>
        {
            _keep = Math.Clamp(context.GuiSettings.Current.BackupKeep, MinKeep, MaxKeep);
            OnPropertyChanged(nameof(Keep));
        };
        context.Settings.ActiveProfileChanged += () => _ = LoadAsync();
    }

    protected override IEnumerable<IRelayCommand> Commands => [BackUpNowCommand, RestoreCommand];

    protected override void OnStateChanged()
    {
        OnPropertyChanged(nameof(ReadingBlock));
        OnPropertyChanged(nameof(ChangingBlock));
    }

    public string? ReadingBlock => Context.ReadingBlock;

    public string? ChangingBlock => Context.ChangingBlock;

    public ObservableCollection<BackupRow> Items { get; } = [];

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool HasBackups { get; private set; }

    /// <summary>Loaded and there are none.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial string? Folder { get; private set; }

    [ObservableProperty]
    public partial ToolMessage? Result { get; private set; }

    /// <summary>How many backups to keep, saved with the app's settings.</summary>
    public decimal? Keep
    {
        get => _keep;
        set
        {
            var keep = (int)Math.Clamp(value ?? _keep, MinKeep, MaxKeep);
            if (keep == _keep)
            {
                return;
            }
            _keep = keep;
            OnPropertyChanged();
            Context.GuiSettings.Current.BackupKeep = keep;
            _ = Context.GuiSettings.SaveAsync();
        }
    }

    /// <summary>Reads the backup folder again. UI thread.</summary>
    public async Task LoadAsync()
    {
        if (Context.Profile is not { } p)
        {
            Items.Clear();
            Folder = null;
            HasBackups = false;
            IsEmpty = false;
            return;
        }
        Folder = ToolsContext.Display(_backups.GetBackupFolder(p));
        IsLoading = Items.Count == 0;
        try
        {
            var list = await _backups.ListAsync(p, CancellationToken.None);
            Items.Clear();
            foreach (var backup in list)
            {
                Items.Add(new BackupRow(backup));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Result = ToolMessage.Danger("Backups couldn't be listed", $"{ToolsContext.Display(_backups.GetBackupFolder(p))} couldn't be read: {e.Message}");
            Context.Log.AppendFileOnly($"Listing backups failed: {e}");
        }
        finally
        {
            IsLoading = false;
            HasBackups = Items.Count > 0;
            IsEmpty = Items.Count == 0;
        }
    }

    private bool CanBackUp() => Context.ReadingBlock is null;

    [RelayCommand(CanExecute = nameof(CanBackUp))]
    private async Task BackUpNowAsync()
    {
        if (Context.Profile is not { } p)
        {
            return;
        }
        Result = null;
        BackupInfo? made = null;
        var result = await Context.RunAsync(
            ToolsViewModel.BackupsSection,
            "Back up saves",
            "BACKING UP",
            "Backing up your saves and settings",
            "",
            async (_, ct) =>
            {
                made = await _backups.CreateAsync(
                    p,
                    BackupService.ManualReason,
                    new Progress<double>(f => Context.Progress.Post(new ProgressSnapshot(f))),
                    ct
                );
            }
        );
        switch (result.Outcome)
        {
            case OperationOutcome.Succeeded when made is not null:
                Result = ToolMessage.Success(
                    $"Backed up {ToolsContext.Count(made.SaveCount, "save", "saves")}",
                    $"{Path.GetFileName(made.Path)}, {DiskInfoService.FormatBytes(made.SizeBytes)}."
                );
                break;
            case OperationOutcome.Cancelled:
                Result = ToolMessage.Info("Backup cancelled", "Nothing was saved.");
                break;
            default:
                Result = ToolGuards.Failure("The backup couldn't be made", result.Friendly);
                break;
        }
        await LoadAsync();
    }

    private bool CanRestore(BackupRow? row) => row is not null && Context.ChangingBlock is null;

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreAsync(BackupRow? row)
    {
        if (Context.Profile is not { } p || row is null)
        {
            return;
        }
        var confirmed = await Context.Dialogs.ConfirmAsync(
            "Restore this backup?",
            $"Puts back the saves, game settings, MCM settings and mod list from {row.Date}. Your current saves are backed up first, so nothing is lost. Saves made since then are kept.",
            "Restore backup"
        );
        if (!confirmed)
        {
            return;
        }
        Result = null;
        var result = await Context.RunAsync(
            ToolsViewModel.BackupsSection,
            "Restore backup",
            "RESTORING",
            "Restoring your saves and settings",
            "",
            (_, ct) => _backups.RestoreAsync(p, row.Info, ct)
        );
        switch (result.Outcome)
        {
            case OperationOutcome.Succeeded:
                Result = ToolMessage.Success(
                    "Backup restored",
                    $"Your saves and settings from {row.Date} are back. What you had before is in the newest backup."
                );
                break;
            case OperationOutcome.Cancelled:
                Result = ToolMessage.Warning(
                    "Restore cancelled",
                    "Some files may already be restored. Your saves from before are in the newest backup."
                );
                break;
            default:
                Result = ToolGuards.Failure("The backup couldn't be restored", result.Friendly);
                break;
        }
        await LoadAsync();
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (Context.Profile is not { } p)
        {
            return;
        }
        var folder = _backups.GetBackupFolder(p);
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Result = ToolMessage.Danger("The backup folder couldn't be created", e.Message, hasDetails: false);
            return;
        }
        var (ok, message) = Context.Dialogs.Reveal(folder);
        if (!ok)
        {
            Result = ToolMessage.Warning("The folder couldn't be opened", message);
        }
    }

    private readonly IBackupService _backups;
    private int _keep;
}

/// <summary>A size shown at the top of the DISK SPACE card.</summary>
/// <param name="FreeBytes">Set on free-space tiles, which turn green or red.</param>
public sealed record UsageChip(string Label, string Value, long? FreeBytes = null)
{
    public bool IsFreeOk => FreeBytes >= DiskInfoService.LowFreeSpaceBytes;

    public bool IsFreeLow => FreeBytes < DiskInfoService.LowFreeSpaceBytes;
}

/// <summary>An outdated archive in the list on the page.</summary>
public sealed record OutdatedRow(OutdatedArchive Archive)
{
    public string Name => Archive.Name;

    public string Size => DiskInfoService.FormatBytes(Archive.SizeBytes);

    public string Date => DateFormat.Date(Archive.LastWriteTime);
}

/// <summary>The DISK SPACE card: what the install takes up, and deleting archives it no longer uses.</summary>
public sealed partial class DiskToolsViewModel : ToolSectionViewModel
{
    internal DiskToolsViewModel(ToolsContext context, CachePruneService prune)
        : base(context)
    {
        _prune = prune;
        Usage.CollectionChanged += (_, _) => OnPropertyChanged(nameof(UsageColumns));
        context.Settings.ActiveProfileChanged += () =>
        {
            ClearOutdated();
            Result = null;
            _ = MeasureAsync();
        };
    }

    protected override IEnumerable<IRelayCommand> Commands => [FindOutdatedCommand, DeleteOutdatedCommand];

    protected override void OnStateChanged()
    {
        Unfinished = Context.Unfinished;
        OnPropertyChanged(nameof(FindBlock));
        OnPropertyChanged(nameof(DeleteBlock));
    }

    public ObservableCollection<UsageChip> Usage { get; } = [];

    /// <summary>The tiles share the card's width, up to four in a row (more mounts wrap).</summary>
    public int UsageColumns => Math.Clamp(Usage.Count, 1, MaxUsageColumns);

    private const int MaxUsageColumns = 4;

    /// <summary>An unfinished install or update may still need the archives, so clean-up waits for it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResume), nameof(ResumePending))]
    public partial UnfinishedRun? Unfinished { get; private set; }

    public bool HasResume => Unfinished is not null;

    public string? ResumePending => Unfinished is { } u ? PausedText(u) : null;

    internal static string PausedText(UnfinishedRun unfinished) =>
        $"{unfinished.What} didn't finish and may still need these archives. {unfinished.ResumeFirst}.";

    public string? FindBlock => ResumePending ?? Context.ReadingBlock;

    public string? DeleteBlock => ResumePending ?? Context.ChangingBlock;

    public ObservableCollection<OutdatedRow> Outdated { get; } = [];

    [ObservableProperty]
    public partial bool HasOutdated { get; private set; }

    [ObservableProperty]
    public partial string? ReclaimText { get; private set; }

    [ObservableProperty]
    public partial string? DeleteText { get; private set; }

    [ObservableProperty]
    public partial ToolMessage? Result { get; private set; }

    /// <summary>Measures the folders, showing "Measuring…" until each is done. UI thread.</summary>
    public async Task MeasureAsync()
    {
        if (Context.Profile is not { } p)
        {
            Usage.Clear();
            return;
        }
        var version = ++_measureVersion;
        var folders = new[] { ("Anomaly", p.Anomaly), ("GAMMA", p.Gamma), ("Download cache", p.Cache) };
        Usage.Clear();
        foreach (var (label, _) in folders)
        {
            Usage.Add(new UsageChip(label, "Measuring…"));
        }
        foreach (var free in FreeSpace(p))
        {
            Usage.Add(free);
        }

        for (var i = 0; i < folders.Length; i++)
        {
            string value;
            try
            {
                value = DiskInfoService.FormatBytes(await Context.Disk.GetDirectorySizeAsync(folders[i].Item2, CancellationToken.None));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                value = "Unknown";
                Context.Log.AppendFileOnly($"Measuring {folders[i].Item2} failed: {e.Message}");
            }
            if (version != _measureVersion)
            {
                return;
            }
            Usage[i] = new UsageChip(folders[i].Item1, value);
        }
    }

    /// <summary>Free space on each drive the install is on, named by drive only when there's more than one.</summary>
    private List<UsageChip> FreeSpace(CliProfile p)
    {
        var mounts = new[] { p.Gamma, p.Anomaly, p.Cache }
            .Select(path => (Path: path, Mount: Context.Disk.GetMount(path)))
            .GroupBy(x => x.Mount?.MountPoint ?? x.Path, StringComparer.Ordinal)
            .ToList();
        var chips = new List<UsageChip>();
        foreach (var mount in mounts)
        {
            if (Context.Disk.GetFreeBytes(mount.First().Path) is not { } free)
            {
                continue;
            }
            var label = mounts.Count == 1 ? "Free" : $"Free on {ToolsContext.Display(mount.Key)}";
            chips.Add(new UsageChip(label, DiskInfoService.FormatBytes(free), free));
        }
        return chips;
    }

    private bool CanFind() => FindBlock is null;

    [RelayCommand(CanExecute = nameof(CanFind))]
    private async Task FindOutdatedAsync()
    {
        if (Context.Profile is not { } p)
        {
            return;
        }
        Result = null;
        ClearOutdated();
        IReadOnlyList<OutdatedArchive>? found = null;
        var result = await Context.RunAsync(
            ToolsViewModel.DiskSection,
            "Find outdated archives",
            "CLEANING UP",
            "Comparing the download cache with GAMMA's addon list",
            "",
            async (sp, ct) => found = await _prune.FindOutdatedAsync(sp, p, ct),
            usesEngine: true
        );
        switch (result.Outcome)
        {
            case OperationOutcome.Succeeded when found is not null:
                ShowOutdated(found);
                break;
            case OperationOutcome.Cancelled:
                Result = ToolMessage.Info("Search cancelled", "Nothing was deleted.");
                break;
            default:
                Result = ToolGuards.Failure("Outdated archives couldn't be found", result.Friendly);
                break;
        }
    }

    private void ShowOutdated(IReadOnlyList<OutdatedArchive> found)
    {
        if (found.Count == 0)
        {
            Result = ToolMessage.Success("No outdated archives", "The download cache only has what this version of GAMMA uses.");
            return;
        }
        foreach (var archive in found)
        {
            Outdated.Add(new OutdatedRow(archive));
        }
        var size = DiskInfoService.FormatBytes(found.Sum(a => a.SizeBytes));
        ReclaimText = $"Reclaim {size}";
        DeleteText = $"Delete {ToolsContext.Count(found.Count, "archive", "archives")} ({size})";
        HasOutdated = true;
        DeleteOutdatedCommand.NotifyCanExecuteChanged();
    }

    private void ClearOutdated()
    {
        Outdated.Clear();
        HasOutdated = false;
        ReclaimText = null;
        DeleteText = null;
        DeleteOutdatedCommand.NotifyCanExecuteChanged();
    }

    private bool CanDelete() => HasOutdated && DeleteBlock is null;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteOutdatedAsync()
    {
        var archives = Outdated.Select(r => r.Archive).ToList();
        var count = ToolsContext.Count(archives.Count, "outdated archive", "outdated archives");
        var confirmed = await Context.Dialogs.ConfirmAsync(
            $"Delete {count}?",
            "They're older versions of addons that this version of GAMMA doesn't use, so your install doesn't change. If an install needs one again, it's downloaded again.",
            DeleteText ?? "Delete archives",
            danger: true
        );
        if (!confirmed)
        {
            return;
        }
        PruneResult? pruned = null;
        var result = await Context.RunAsync(
            ToolsViewModel.DiskSection,
            "Delete outdated archives",
            "CLEANING UP",
            "Deleting outdated archives",
            "",
            async (_, ct) => pruned = await _prune.DeleteAsync(archives, ct)
        );
        ClearOutdated();
        switch (result.Outcome)
        {
            case OperationOutcome.Succeeded when pruned is not null:
                foreach (var (archive, error) in pruned.Failed)
                {
                    Context.Log.Append($"Couldn't delete {archive.Path}: {error}");
                }
                var freed = $"Deleted {ToolsContext.Count(pruned.Deleted, "archive", "archives")} and freed {DiskInfoService.FormatBytes(pruned.FreedBytes)}.";
                Result = pruned.Failed.Count == 0
                    ? ToolMessage.Success("Outdated archives deleted", freed)
                    : new ToolMessage(
                        CalloutSeverity.Warning,
                        $"{ToolsContext.Count(pruned.Failed.Count, "archive", "archives")} couldn't be deleted",
                        $"{freed} {pruned.Failed[0].Error}",
                        HasDetails: true
                    );
                break;
            case OperationOutcome.Cancelled:
                Result = ToolMessage.Info("Deleting cancelled", "Some archives may already be deleted. Find outdated archives again to see what's left.");
                break;
            default:
                Result = ToolGuards.Failure("Outdated archives couldn't be deleted", result.Friendly);
                break;
        }
        await MeasureAsync();
    }

    private readonly CachePruneService _prune;
    private int _measureVersion;
}

/// <summary>The OFFLINE ARCHIVE card: the download cache packed into one file for installing without internet.</summary>
public sealed partial class OfflineArchiveViewModel : ToolSectionViewModel
{
    internal OfflineArchiveViewModel(ToolsContext context)
        : base(context) { }

    protected override IEnumerable<IRelayCommand> Commands => [CreateCommand];

    protected override void OnStateChanged() => OnPropertyChanged(nameof(ReadingBlock));

    public string? ReadingBlock => Context.ReadingBlock;

    [ObservableProperty]
    public partial ToolMessage? Result { get; private set; }

    /// <summary>The archive just made, for Open folder.</summary>
    [ObservableProperty]
    public partial string? CreatedPath { get; private set; }

    private bool CanCreate() => Context.ReadingBlock is null;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task CreateAsync()
    {
        if (Context.Profile is not { } p)
        {
            return;
        }
        Result = null;
        CreatedPath = null;
        if (OfflineBackupService.CheckSource(p) is { } problem)
        {
            Result = ToolMessage.Danger("This cache can't be archived", problem, hasDetails: false);
            return;
        }
        var version = await Task.Run(() => OfflineBackupService.TryGetGammaVersion(p.Cache, p.StalkerGammaRepoBranch));
        var startAt = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(p.Gamma)));
        var output = await Context.Dialogs.PickSaveFileAsync(
            "Save the offline archive",
            OfflineBackupService.GetFileName(version, DateTime.Now),
            startAt,
            "tar"
        );
        if (string.IsNullOrWhiteSpace(output))
        {
            return;
        }

        OfflineArchiveResult? made = null;
        var result = await Context.RunAsync(
            ToolsViewModel.ArchiveSection,
            "Create offline archive",
            "ARCHIVING",
            "Writing the offline archive",
            "",
            async (_, ct) =>
            {
                made = await OfflineBackupService.CreateAsync(
                    p,
                    output,
                    fraction => Context.Progress.Post(new ProgressSnapshot(fraction)),
                    ct
                );
            }
        );
        switch (result.Outcome)
        {
            case OperationOutcome.Succeeded when made is not null:
                CreatedPath = made.Path;
                Result = ToolMessage.Success(
                    "Offline archive created",
                    $"Archived {ToolsContext.Count(made.Files, "file", "files")} ({DiskInfoService.FormatBytes(made.Bytes)}) to {ToolsContext.Display(made.Path)}."
                );
                break;
            case OperationOutcome.Cancelled:
                Result = ToolMessage.Info("Archive cancelled", "The unfinished file was deleted.");
                break;
            default:
                Result = ToolGuards.Failure("The offline archive couldn't be created", result.Friendly);
                break;
        }
    }

    [RelayCommand]
    private void OpenFolder()
    {
        var (ok, message) = Context.Dialogs.Reveal(CreatedPath);
        if (!ok)
        {
            Result = ToolMessage.Warning("The folder couldn't be opened", message);
        }
    }
}

/// <summary>The GAME FIXES card: quick fixes for stutter and crashes.</summary>
public sealed partial class GameFixesViewModel : ToolSectionViewModel
{
    internal GameFixesViewModel(ToolsContext context, AnomalyService anomaly)
        : base(context) => _anomaly = anomaly;

    protected override IEnumerable<IRelayCommand> Commands => [PurgeShaderCacheCommand, DeleteReshadeCommand];

    protected override void OnStateChanged() => OnPropertyChanged(nameof(ChangingBlock));

    public string? ChangingBlock => Context.ChangingBlock;

    [ObservableProperty]
    public partial ToolMessage? ShaderResult { get; private set; }

    [ObservableProperty]
    public partial ToolMessage? ReshadeResult { get; private set; }

    private bool CanChange() => Context.ChangingBlock is null;

    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task PurgeShaderCacheAsync()
    {
        if (Context.Profile is not { } p)
        {
            return;
        }
        ShaderResult = null;
        var purged = false;
        var result = await Context.RunAsync(
            ToolsViewModel.FixesSection,
            "Purge shader cache",
            "CLEANING UP",
            "Purging the shader cache",
            "",
            (_, _) =>
            {
                purged = _anomaly.PurgeShaderCache(p.Anomaly);
                return Task.CompletedTask;
            }
        );
        ShaderResult = result.Outcome switch
        {
            OperationOutcome.Succeeded when purged => ToolMessage.Success(
                "Shader cache purged",
                "The game builds its shaders again the next time it starts, so the first load takes longer."
            ),
            OperationOutcome.Succeeded => ToolMessage.Info("There was no shader cache to purge", "The game builds one the next time it starts."),
            _ => ToolGuards.Failure("The shader cache couldn't be purged", result.Friendly),
        };
    }

    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task DeleteReshadeAsync()
    {
        if (Context.Profile is not { } p)
        {
            return;
        }
        var confirmed = await Context.Dialogs.ConfirmAsync(
            "Delete ReShade files?",
            "Removes ReShade's dxgi.dll and d3d9.dll, its settings and presets, and the reshade-shaders folder from Anomaly's bin folder. The game runs without ReShade's effects afterwards.",
            "Delete ReShade files",
            danger: true
        );
        if (!confirmed)
        {
            return;
        }
        ReshadeResult = null;
        List<string>? deleted = null;
        var result = await Context.RunAsync(
            ToolsViewModel.FixesSection,
            "Delete ReShade files",
            "CLEANING UP",
            "Deleting ReShade files",
            "",
            (_, _) =>
            {
                deleted = _anomaly.DeleteReshade(p.Anomaly);
                return Task.CompletedTask;
            }
        );
        ReshadeResult = result.Outcome switch
        {
            OperationOutcome.Succeeded when deleted is { Count: > 0 } => ToolMessage.Success("ReShade files deleted", $"Deleted {string.Join(", ", deleted)}."),
            OperationOutcome.Succeeded => ToolMessage.Info("ReShade isn't installed", "There were no ReShade files in Anomaly's bin folder."),
            _ when result.Error is IOException e => ToolMessage.Danger("ReShade was only partly removed", char.ToUpperInvariant(e.Message[0]) + e.Message[1..]),
            _ => ToolGuards.Failure("ReShade files couldn't be deleted", result.Friendly),
        };
    }

    private readonly AnomalyService _anomaly;
}
