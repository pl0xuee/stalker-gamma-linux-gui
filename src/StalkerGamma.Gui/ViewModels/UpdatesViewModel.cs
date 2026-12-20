using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Updates;

namespace StalkerGamma.Gui.ViewModels;

/// <summary>What the body of the Updates page shows.</summary>
public enum UpdatesPageState
{
    NeverChecked,
    NotInstalled,
    Applying,
    Checking,
    CheckFailed,
    CheckCancelled,
    UpdatesFound,
    UpToDate,

    /// <summary>A check in an earlier session found updates; the list itself isn't kept.</summary>
    FoundEarlier,
}

public partial class UpdatesViewModel : ViewModelBase, IPageViewModel
{
    public const string CheckSection = "check";

    internal const string BackupSkippedNote =
        "Your saves weren't backed up first: this build can't make backups. Copy your saves folder yourself before the next update.";

    public UpdatesViewModel(
        OperationRunner runner,
        SettingsService settings,
        GuiSettingsService guiSettings,
        ResumeService resume,
        UpdateStatusService status,
        UpdateCheckCoordinator checks,
        UpdateApplier applier,
        GameProcessService games,
        InstallStateService installState,
        ProgressTracker progress,
        IDialogService dialogs,
        NavigationService navigation,
        LogService log
    )
    {
        _runner = runner;
        _settings = settings;
        _guiSettings = guiSettings;
        _resume = resume;
        _status = status;
        _checks = checks;
        _applier = applier;
        _games = games;
        _installState = installState;
        _dialogs = dialogs;
        _navigation = navigation;
        _log = log;
        Progress = progress;

        var saved = guiSettings.Current.LastUpdateOptions ?? DefaultOptions;
        _loadingOptions = true;
        PreserveUserLtx = saved.PreserveUserLtx;
        PreserveMcm = saved.PreserveMcm;
        UseGitRepoMirror = saved.UseGitRepoMirror;
        AutoRetry = saved.AutoRetry;
        BackupFirst = guiSettings.Current.BackupBeforeUpdate;
        _loadingOptions = false;

        runner.PropertyChanged += OnSourceChanged;
        checks.PropertyChanged += OnSourceChanged;
        status.Changed += Refresh;
        games.Changed += Refresh;
        installState.Changed += OnInstallStateChanged;
        // Keeps "Checked 2 min ago" true while the page stays open.
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => RefreshTimes());
        RefreshResume();
        Refresh();
    }

    public static readonly UpdateRunOptions DefaultOptions = new(
        PreserveUserLtx: true,
        PreserveMcm: true,
        UseGitRepoMirror: false,
        AutoRetry: true,
        DownloadThreads: null
    );

    /// <summary>The running update's progress, for the progress panel and the Activity list.</summary>
    public ProgressTracker Progress { get; }

    public ObservableCollection<UpdateRow> Rows { get; } = [];

    /// <summary>Commits since the installed version, per repository, under What's new.</summary>
    public ObservableCollection<RepoChangelog> Changelogs { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(IsNotInstalled),
        nameof(IsApplying),
        nameof(IsChecking),
        nameof(IsNeverChecked),
        nameof(IsCheckFailed),
        nameof(IsCheckCancelled),
        nameof(IsUpToDate),
        nameof(IsFoundEarlier),
        nameof(HasUpdates),
        nameof(ShowActions)
    )]
    public partial UpdatesPageState State { get; private set; }

    public bool IsNotInstalled => State == UpdatesPageState.NotInstalled;
    public bool IsApplying => State == UpdatesPageState.Applying;
    public bool IsChecking => State == UpdatesPageState.Checking;
    public bool IsNeverChecked => State == UpdatesPageState.NeverChecked;
    public bool IsCheckFailed => State == UpdatesPageState.CheckFailed;
    public bool IsCheckCancelled => State == UpdatesPageState.CheckCancelled;
    public bool IsUpToDate => State == UpdatesPageState.UpToDate;
    public bool IsFoundEarlier => State == UpdatesPageState.FoundEarlier;
    public bool HasUpdates => State == UpdatesPageState.UpdatesFound;

    /// <summary>Check, Apply and the options; hidden when there's nothing to update or it's running.</summary>
    public bool ShowActions => State is not (UpdatesPageState.NotInstalled or UpdatesPageState.Applying);

    // Summary chips

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(UpdatedText),
        nameof(NewText),
        nameof(RemovedText),
        nameof(HasUpdated),
        nameof(HasNew),
        nameof(HasRemoved)
    )]
    public partial UpdateCounts Counts { get; private set; } = UpdateCounts.None;

    public bool HasUpdated => Counts.Updated > 0;
    public bool HasNew => Counts.New > 0;
    public bool HasRemoved => Counts.Removed > 0;

    public string UpdatedText => $"Updated {Counts.Updated}";
    public string NewText => $"New {Counts.New}";
    public string RemovedText => $"Removed {Counts.Removed}";

    [ObservableProperty]
    public partial bool ShowCounts { get; private set; }

    /// <summary>"Checked 2 min ago"; empty before the first check.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCheckedText))]
    public partial string CheckedText { get; private set; } = "";

    public bool HasCheckedText => CheckedText.Length > 0;

    /// <summary>Title of the empty state for updates found in an earlier session.</summary>
    [ObservableProperty]
    public partial string FoundEarlierTitle { get; private set; } = "";

    /// <summary>Repos that couldn't be reached, so the list may be missing their updates.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUncheckedRepos))]
    public partial string UncheckedReposText { get; private set; } = "";

    public bool HasUncheckedRepos => UncheckedReposText.Length > 0;

    [ObservableProperty]
    public partial bool HasChangelog { get; private set; }

    /// <summary>"23 commits" on the What's new header.</summary>
    [ObservableProperty]
    public partial string ChangelogSummary { get; private set; } = "";

    // Buttons

    [ObservableProperty]
    public partial string ApplyText { get; private set; } = "Apply updates";

    /// <summary>What Apply does, or why it can't run right now.</summary>
    [ObservableProperty]
    public partial string ApplyTip { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsCheckAccent { get; private set; }

    [ObservableProperty]
    public partial bool IsApplyAccent { get; private set; }

    // Options, remembered between runs

    [ObservableProperty]
    public partial bool PreserveUserLtx { get; set; }

    [ObservableProperty]
    public partial bool PreserveMcm { get; set; }

    [ObservableProperty]
    public partial bool UseGitRepoMirror { get; set; }

    [ObservableProperty]
    public partial bool AutoRetry { get; set; }

    [ObservableProperty]
    public partial bool BackupFirst { get; set; }

    // Banners

    [ObservableProperty]
    public partial string CheckFailureTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string CheckFailureMessage { get; private set; } = "";

    /// <summary>An update stopped part way and left resume.txt behind.</summary>
    [ObservableProperty]
    public partial bool HasUpdateResume { get; private set; }

    /// <summary>An install stopped part way; updating on top of it would leave GAMMA broken.</summary>
    [ObservableProperty]
    public partial bool HasInstallResume { get; private set; }

    [ObservableProperty]
    public partial bool ShowResumeBanner { get; private set; }

    [ObservableProperty]
    public partial bool ShowGameRunning { get; private set; }

    /// <summary>Something other than an update is running, e.g. an install.</summary>
    [ObservableProperty]
    public partial string BusyElsewhereTitle { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsBusyElsewhere { get; private set; }

    /// <summary>How the last update run ended, shown until the next check or run.</summary>
    [ObservableProperty]
    public partial bool HasOutcome { get; private set; }

    [ObservableProperty]
    public partial CalloutSeverity OutcomeSeverity { get; private set; }

    [ObservableProperty]
    public partial string OutcomeTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string OutcomeMessage { get; private set; } = "";

    [ObservableProperty]
    public partial bool OutcomeCanResume { get; private set; }

    [ObservableProperty]
    public partial bool OutcomeHasDetails { get; private set; }

    public async Task OnNavigatedToAsync(string? section)
    {
        _installState.Refresh();
        RefreshResume();
        Refresh();
        if (section == CheckSection)
        {
            if (CheckCommand.CanExecute(null))
            {
                await CheckCommand.ExecuteAsync(null);
            }
        }
        else if (
            // Updates were found in an earlier session: fetch the list again so it can be applied.
            _checks.Result is null
            && !_checks.IsChecking
            && _checks.Failure is null
            && _status.LastOutcome == UpdateCheckOutcome.UpdatesAvailable
            && _guiSettings.Current.CheckUpdatesOnStartup
            && _installState.Current.GammaInstalled
            && !_runner.IsBusy
        )
        {
            _ = _checks.CheckAsync(quiet: true);
        }
    }

    /// <summary>What the page body shows, from what's installed, running and known.</summary>
    internal static UpdatesPageState Classify(
        bool installed,
        bool applying,
        bool checking,
        UpdateCheckResult? result,
        bool checkFailed,
        bool checkCancelled,
        UpdateCheckOutcome lastOutcome
    )
    {
        if (applying)
        {
            return UpdatesPageState.Applying;
        }
        if (!installed)
        {
            return UpdatesPageState.NotInstalled;
        }
        if (checking)
        {
            return UpdatesPageState.Checking;
        }
        if (checkFailed)
        {
            return UpdatesPageState.CheckFailed;
        }
        if (result is not null)
        {
            return result.Rows.Count > 0 ? UpdatesPageState.UpdatesFound : UpdatesPageState.UpToDate;
        }
        if (checkCancelled)
        {
            return UpdatesPageState.CheckCancelled;
        }
        return lastOutcome switch
        {
            UpdateCheckOutcome.UpdatesAvailable => UpdatesPageState.FoundEarlier,
            UpdateCheckOutcome.UpToDate => UpdatesPageState.UpToDate,
            _ => UpdatesPageState.NeverChecked,
        };
    }

    internal static string ApplyLabel(int count) =>
        count switch
        {
            0 => "Apply updates",
            1 => "Apply 1 update",
            _ => $"Apply {count} updates",
        };

    /// <summary>Why Apply is disabled, most pressing first; null when it can run.</summary>
    internal static string? ApplyBlockedReason(
        bool busy,
        bool installUnfinished,
        bool gameRunning,
        bool hasList,
        int count
    ) =>
        busy ? Strings.FinishRunningOperation
        : installUnfinished ? "An install didn't finish. Resume it on the Install page first."
        : gameRunning ? "Close S.T.A.L.K.E.R. Anomaly and Mod Organizer first. Updates replace files they have open."
        : !hasList ? "Check for updates first."
        : count == 0 ? "Nothing to apply. GAMMA is up to date."
        : null;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        ClearOutcome();
        await _checks.CheckAsync(quiet: false);
    }

    private bool CanCheck() => _installState.Current.GammaInstalled && !_runner.IsBusy;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private Task ApplyAsync() => RunApplyAsync(resume: false);

    private bool CanApply() =>
        _installState.Current.GammaInstalled
        && ApplyBlockedReason(_runner.IsBusy, HasInstallResume, _games.IsAnyRunning, true, Rows.Count) is null;

    [RelayCommand(CanExecute = nameof(CanResumeUpdate))]
    private Task ResumeUpdateAsync() => RunApplyAsync(resume: true);

    private bool CanResumeUpdate() => HasUpdateResume && !_runner.IsBusy && !_games.IsAnyRunning;

    [RelayCommand(CanExecute = nameof(CanDiscardResume))]
    private async Task DiscardResumeAsync()
    {
        if (_settings.ActiveProfile is not { } p)
        {
            return;
        }
        var confirmed = await _dialogs.ConfirmAsync(
            "Discard the unfinished update?",
            "The next update starts over and checks every mod again. Mods it already updated stay updated.",
            "Discard",
            danger: true
        );
        if (!confirmed || _runner.IsBusy)
        {
            return;
        }
        _resume.Delete(p.Gamma);
        ClearOutcome();
        RefreshResume();
        _installState.Refresh();
    }

    private bool CanDiscardResume() => HasUpdateResume && !_runner.IsBusy;

    /// <summary>Stops the running check or update.</summary>
    [RelayCommand]
    private void Cancel() => _runner.Cancel();

    [RelayCommand]
    private async Task CopyDetailsAsync()
    {
        if (_details is { Length: > 0 } details)
        {
            await _dialogs.CopyTextAsync(details);
        }
    }

    [RelayCommand]
    private void OpenInstall() => _navigation.Navigate(PageKey.Install);

    [RelayCommand]
    private void OpenCompare(RepoChangelog? changelog)
    {
        if (changelog?.CompareUrl is { } url)
        {
            var (ok, message) = _dialogs.OpenUrl(url);
            if (!ok)
            {
                _log.Append(message);
            }
        }
    }

    [RelayCommand]
    private void DismissOutcome() => ClearOutcome();

    private async Task RunApplyAsync(bool resume)
    {
        if (_settings.ActiveProfile is not { } p)
        {
            return;
        }
        // A resumed run continues with the choices it started with.
        var options = (resume ? _resume.LoadRunOptions(p.Gamma)?.Update : null) ?? CurrentOptions();
        var backupFirst = BackupFirst;
        var count = Rows.Count;
        ClearOutcome();
        var sink = new TrackerProgress(Progress);
        var result = await _runner.RunAsync(
            resume ? "Resume update" : "Update",
            (sp, ct) => _applier.RunAsync(sp, p, options, backupFirst, resume, () => _games.IsAnyRunning, sink, ct),
            OperationKind.Update,
            options.DownloadThreads,
            useGitRepoMirror: options.UseGitRepoMirror
        );
        RefreshResume();
        ShowOutcome(result, sink.Backup, backupFirst && sink.BackupSkipped, resume ? 0 : count);
        if (result.Outcome == OperationOutcome.Succeeded)
        {
            _checks.ClearAfterApply();
            // Refreshes the summary: anything published while the update ran shows up.
            _ = _checks.CheckAsync(quiet: true);
        }
        Refresh();
    }

    /// <summary>The page's own record of how the run ended, kept until the next check or run.</summary>
    /// <param name="backupSkipped">A backup was asked for but this build can't make one.</param>
    private void ShowOutcome(OperationResult result, BackupInfo? backup, bool backupSkipped, int count)
    {
        _details = null;
        OutcomeCanResume = false;
        switch (result.Outcome)
        {
            case OperationOutcome.Succeeded:
                // Applied, but without the safety net the player asked for: worth a warning.
                OutcomeSeverity = backupSkipped ? CalloutSeverity.Warning : CalloutSeverity.Success;
                OutcomeTitle = "Updates applied";
                var applied = count switch
                {
                    0 => "GAMMA is up to date.",
                    1 => "1 change is installed.",
                    _ => $"{count} changes are installed.",
                };
                OutcomeMessage = backup is null
                    ? applied
                    : $"{applied} Your saves were backed up first, to {HomeRelative(backup.Path)}.";
                break;
            case OperationOutcome.Cancelled:
                OutcomeSeverity = CalloutSeverity.Info;
                OutcomeTitle = "Update cancelled";
                OutcomeMessage = HasUpdateResume
                    ? "Nothing was rolled back; press Resume to continue."
                    : "Nothing was rolled back. Apply the updates again to continue.";
                OutcomeCanResume = HasUpdateResume;
                break;
            default:
                OutcomeSeverity = CalloutSeverity.Danger;
                _details = result.Friendly?.Detail ?? result.Error?.ToString();
                if (result.Error is UpdateBackupException backupError)
                {
                    OutcomeTitle = "Update stopped: your saves couldn't be backed up";
                    OutcomeMessage =
                        $"{FailureAdvisor.Describe(backupError.InnerException!).Message} Nothing was changed. Fix that, or untick Back up saves first, then apply again.";
                }
                else
                {
                    var friendly = result.Friendly ?? FailureAdvisor.Describe(result.Error ?? new InvalidOperationException("The update failed."));
                    OutcomeTitle = $"Update failed: {LowerFirst(friendly.Title)}";
                    OutcomeCanResume = HasUpdateResume && friendly.CanResume;
                    OutcomeMessage = OutcomeCanResume
                        ? friendly.Message
                        : NextStep(friendly.Message, "apply the updates again");
                }
                break;
        }
        if (backupSkipped)
        {
            OutcomeMessage = $"{Sentence(OutcomeMessage)} {BackupSkippedNote}";
        }
        OutcomeHasDetails = !string.IsNullOrEmpty(_details);
        HasOutcome = true;
    }

    private void ClearOutcome()
    {
        HasOutcome = false;
        OutcomeCanResume = false;
        OutcomeHasDetails = false;
        _details = null;
        Refresh();
    }

    private UpdateRunOptions CurrentOptions() =>
        new(PreserveUserLtx, PreserveMcm, UseGitRepoMirror, AutoRetry, DownloadThreads: null);

    partial void OnPreserveUserLtxChanged(bool value) => SaveOptions();

    partial void OnPreserveMcmChanged(bool value) => SaveOptions();

    partial void OnUseGitRepoMirrorChanged(bool value) => SaveOptions();

    partial void OnAutoRetryChanged(bool value) => SaveOptions();

    partial void OnBackupFirstChanged(bool value) => SaveOptions();

    private void SaveOptions()
    {
        if (_loadingOptions)
        {
            return;
        }
        var saved = _guiSettings.Current;
        saved.LastUpdateOptions = CurrentOptions();
        saved.BackupBeforeUpdate = BackupFirst;
        _ = SaveGuiSettingsAsync();
        Refresh();
    }

    private async Task SaveGuiSettingsAsync()
    {
        try
        {
            await _guiSettings.SaveAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Append($"Couldn't save the update options: {e.Message}");
        }
    }

    private void RefreshResume()
    {
        var pending = _resume.Find(_settings.ActiveProfile?.Gamma)?.Command;
        HasUpdateResume = pending == ResumeService.UpdateApplyCommand;
        HasInstallResume = pending == ResumeService.FullInstallCommand;
    }

    private void OnInstallStateChanged()
    {
        RefreshResume();
        Refresh();
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        if (_refreshing)
        {
            return;
        }
        _refreshing = true;
        try
        {
            RefreshCore();
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void RefreshCore()
    {
        var installed = _installState.Current.GammaInstalled;
        var busy = _runner.IsBusy;
        var applying = busy && _runner.CurrentKind == OperationKind.Update;
        var result = _checks.Result;

        State = Classify(
            installed,
            applying,
            _checks.IsChecking,
            result,
            _checks.Failure is not null,
            _checks.WasCancelled,
            _status.LastOutcome
        );

        SyncRows(result);
        Counts = UpdateRows.Count(Rows);
        ShowCounts = result is not null && Rows.Count > 0 && State == UpdatesPageState.UpdatesFound;
        UncheckedReposText = result?.UncheckedRepos is { Count: > 0 } skipped && installed
            ? $"Couldn't reach {string.Join(", ", skipped)}, so updates to {(skipped.Count == 1 ? "it" : "them")} aren't listed. They're checked again next time."
            : "";
        RefreshTimes();

        if (_checks.Failure is { } failure)
        {
            CheckFailureTitle = $"Couldn't check for updates: {LowerFirst(failure.Title)}";
            CheckFailureMessage = NextStep(failure.Message, "press Try again");
        }

        ApplyText = ApplyLabel(Rows.Count);
        ApplyTip =
            ApplyBlockedReason(busy, HasInstallResume, _games.IsAnyRunning, result is not null, Rows.Count)
            ?? (BackupFirst
                ? "Download and install the changes listed below. Your saves are backed up first."
                : "Download and install the changes listed below.");

        ShowResumeBanner = installed && HasUpdateResume && !HasOutcome && !applying;
        ShowGameRunning = installed && _games.IsAnyRunning && !applying && (Rows.Count > 0 || HasUpdateResume);
        IsBusyElsewhere = busy && _runner.CurrentKind is not (OperationKind.Update or OperationKind.UpdateCheck);
        BusyElsewhereTitle = IsBusyElsewhere ? $"{_runner.CurrentOperation ?? "Another task"} is running" : "";

        // One accent per state: Resume (or Go to Install) when a run is waiting to be finished,
        // else Apply when there is something to apply, else Check.
        var resumeIsAccent = ShowResumeBanner || (HasOutcome && OutcomeCanResume) || HasInstallResume;
        IsApplyAccent = Rows.Count > 0 && !resumeIsAccent;
        IsCheckAccent = Rows.Count == 0 && !resumeIsAccent && State != UpdatesPageState.CheckFailed;

        CheckCommand.NotifyCanExecuteChanged();
        ApplyCommand.NotifyCanExecuteChanged();
        ResumeUpdateCommand.NotifyCanExecuteChanged();
        DiscardResumeCommand.NotifyCanExecuteChanged();
    }

    private void SyncRows(UpdateCheckResult? result)
    {
        if (ReferenceEquals(result, _shownResult))
        {
            return;
        }
        _shownResult = result;
        Rows.Clear();
        Changelogs.Clear();
        foreach (var row in result?.Rows ?? [])
        {
            Rows.Add(row);
        }
        foreach (var changelog in result?.Changelogs ?? [])
        {
            Changelogs.Add(changelog);
        }
        HasChangelog = Changelogs.Count > 0;
        ChangelogSummary = UpdateRows.Commits(Changelogs.Sum(c => c.TotalCommits));
    }

    private void RefreshTimes()
    {
        var now = DateTimeOffset.UtcNow;
        var last = _status.LastCheckedUtc;
        CheckedText = last is { } l ? $"Checked {RelativeTime.Ago(l, now)}" : "";
        var pending = _status.PendingCount;
        FoundEarlierTitle = last is { } found
            ? $"{(pending == 1 ? "1 update was" : $"{pending} updates were")} found {RelativeTime.Ago(found, now)}"
            : "";
    }

    /// <summary>
    /// The advice is written for the Install page's Resume button; points it at the step this
    /// page offers instead, e.g. "press Try again".
    /// </summary>
    internal static string NextStep(string advice, string step) =>
        advice.Replace("press Resume", step, StringComparison.Ordinal);

    /// <summary>Ends <paramref name="s"/> with a full stop, so another sentence can follow it.</summary>
    internal static string Sentence(string s)
    {
        var trimmed = s.TrimEnd();
        return trimmed.Length == 0 || trimmed[^1] is '.' or '!' or '?' ? trimmed : trimmed + ".";
    }

    private static string LowerFirst(string s) =>
        s.Length > 1 && char.IsUpper(s[0]) && !char.IsUpper(s[1]) ? char.ToLowerInvariant(s[0]) + s[1..] : s;

    private static string HomeRelative(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return !string.IsNullOrEmpty(home) && path.StartsWith(home + "/", StringComparison.Ordinal)
            ? "~" + path[home.Length..]
            : path;
    }

    /// <summary>Feeds the run's own steps (the saves backup) into the shared progress tracker.</summary>
    private sealed class TrackerProgress(ProgressTracker tracker) : IUpdateApplyProgress
    {
        private const string BackupRow = "Saves backup";

        public BackupInfo? Backup { get; private set; }

        public bool BackupSkipped { get; private set; }

        public void Stage(string stage) => Dispatcher.UIThread.Post(() => tracker.SetStage(stage));

        public void BackupProgress(double fraction) =>
            Dispatcher.UIThread.Post(() =>
                tracker.ReportRow(BackupRow, "Backing up", fraction, ProgressText.Percent(fraction), RowState.Active)
            );

        public void BackupFinished(BackupInfo? backup)
        {
            Backup = backup;
            BackupSkipped = backup is null;
            Dispatcher.UIThread.Post(() =>
                tracker.ReportRow(
                    BackupRow,
                    backup is null ? "Skipped" : "Backed up",
                    1,
                    backup is null ? "Not available in this build" : ProgressText.Bytes(backup.SizeBytes),
                    RowState.Done
                )
            );
        }

        public void BackupFailed(string reason) =>
            Dispatcher.UIThread.Post(() => tracker.ReportRow(BackupRow, "Failed", null, reason, RowState.Failed));
    }

    private readonly OperationRunner _runner;
    private readonly SettingsService _settings;
    private readonly GuiSettingsService _guiSettings;
    private readonly ResumeService _resume;
    private readonly UpdateStatusService _status;
    private readonly UpdateCheckCoordinator _checks;
    private readonly UpdateApplier _applier;
    private readonly GameProcessService _games;
    private readonly InstallStateService _installState;
    private readonly IDialogService _dialogs;
    private readonly NavigationService _navigation;
    private readonly LogService _log;
    private readonly DispatcherTimer _clock;
    private readonly bool _loadingOptions;
    private UpdateCheckResult? _shownResult;
    private string? _details;
    private bool _refreshing;
}
