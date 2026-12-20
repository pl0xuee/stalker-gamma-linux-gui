using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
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
using StalkerGamma.Gui.Services.Install;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.ViewModels;

/// <summary>
/// The Install page: one button that installs GAMMA (and adds it to Steam), Resume for a run
/// that stopped, the folders and disk check before it starts, and the advanced choices.
/// </summary>
public partial class InstallViewModel : ViewModelBase, IPageViewModel
{
    public const string GameRunningReason = "Close the game and Mod Organizer first";

    public InstallViewModel(
        OperationRunner runner,
        SettingsService settings,
        GuiSettingsService guiSettings,
        LogService log,
        ProgressTracker progress,
        GammaOperations operations,
        SteamPreflightService steamPreflight,
        SteamIntegrationService steamIntegration,
        ResumeService resume,
        InstallStateService installState,
        GameProcessService games,
        DiskInfoService disk,
        DiskPreflightService diskPreflight,
        OfflineArchiveService offlineArchive,
        NavigationService navigation,
        IDialogService dialogs
    )
    {
        _runner = runner;
        _settings = settings;
        _guiSettings = guiSettings;
        _log = log;
        _progress = progress;
        _operations = operations;
        _steamPreflight = steamPreflight;
        _steamIntegration = steamIntegration;
        _resume = resume;
        _installState = installState;
        _games = games;
        _disk = disk;
        _diskPreflight = diskPreflight;
        _offlineArchive = offlineArchive;
        _navigation = navigation;
        _dialogs = dialogs;

        RestoreOptions();
        AdvancedExpanded = guiSettings.Current.InstallAdvancedExpanded;

        runner.PropertyChanged += OnRunnerChanged;
        installState.Changed += Refresh;
        settings.ActiveProfileChanged += Refresh;
        games.Changed += RefreshCommands;
        progress.Rows.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ShowActivity));
        Refresh();
    }

    // ---- State the view binds to ----

    public ProgressTracker Progress => _progress;

    public ObservableCollection<ModProgressRow> ModRows => _progress.Rows;

    /// <summary>
    /// The Activity table, while an install runs and after it ends with a result to explain;
    /// never for another page's operation, and never empty.
    /// </summary>
    public bool ShowActivity =>
        ModRows.Count > 0
        && (IsRunning || (Outcome is not null && _progress.Kind is OperationKind.Install or OperationKind.AnomalyInstall));

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(IsFresh),
        nameof(IsResume),
        nameof(IsRunning),
        nameof(IsInstalled),
        nameof(ShowInstalledCallout),
        nameof(ShowOutcomeCallout),
        nameof(ShowActivity)
    )]
    public partial InstallHeroState HeroState { get; private set; }

    public bool IsFresh => HeroState == InstallHeroState.Fresh;
    public bool IsResume => HeroState == InstallHeroState.Resume;
    public bool IsRunning => HeroState == InstallHeroState.Running;
    public bool IsInstalled => HeroState == InstallHeroState.Installed;

    /// <summary>The installed card shows unless a result (e.g. Steam setup didn't finish) takes its place.</summary>
    public bool ShowInstalledCallout => IsInstalled && (Outcome is null || Outcome.Kind == InstallOutcomeKind.Installed);

    /// <summary>A successful install's own result is told by the installed card instead.</summary>
    public bool ShowOutcomeCallout => Outcome is not null && !ShowInstalledCallout;

    public string InstalledTitle => Outcome is { Kind: InstallOutcomeKind.Installed } o ? o.Title : "GAMMA is installed";

    public string InstalledMessage =>
        Outcome is { Kind: InstallOutcomeKind.Installed } o ? $"{o.Message} {InstalledText}" : InstalledText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoProfile))]
    public partial bool HasProfile { get; private set; }

    public bool HasNoProfile => !HasProfile;

    /// <summary>Where a new profile puts its three folders; only used while there's no profile.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstallRootDisplay))]
    public partial string InstallRoot { get; private set; } = SettingsService.DefaultInstallRoot;

    public string InstallRootDisplay => InstallText.HomeRelative(InstallRoot);

    [ObservableProperty]
    public partial string AnomalyPath { get; private set; } = "";

    [ObservableProperty]
    public partial string GammaPath { get; private set; } = "";

    [ObservableProperty]
    public partial string CachePath { get; private set; } = "";

    public string AnomalyPathDisplay => InstallText.HomeRelative(AnomalyPath);
    public string GammaPathDisplay => InstallText.HomeRelative(GammaPath);
    public string CachePathDisplay => InstallText.HomeRelative(CachePath);

    /// <summary>"about 140 GB on disk".</summary>
    public string SizeChipText => $"about {InstallText.RoundedGigabytes(DiskPreflightService.EstimateTotal(Minimal))} on disk";

    /// <summary>"312.4 GB free on ~", or empty when the free space can't be read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFreeSpace))]
    public partial string FreeSpaceText { get; private set; } = "";

    public bool HasFreeSpace => FreeSpaceText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FreeSpaceOk))]
    public partial bool FreeSpaceShort { get; private set; }

    public bool FreeSpaceOk => !FreeSpaceShort;

    /// <summary>The install folder is on a drive Proton can't run the game from reliably.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLocationWarning))]
    public partial string? LocationWarning { get; private set; }

    public bool HasLocationWarning => LocationWarning is not null;

    /// <summary>"Full install · minimal · started Dec 18, 2:05 PM", for the Resume card.</summary>
    [ObservableProperty]
    public partial string ResumeDescription { get; private set; } = "";

    /// <summary>The installed card's line: version and folder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstalledMessage))]
    public partial string InstalledText { get; private set; } = "";

    // ---- Checks before a run ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartBlockedReason), nameof(AnomalyOnlyBlockedReason))]
    public partial bool IsPreparing { get; private set; }

    [ObservableProperty]
    public partial string PreparingText { get; private set; } = "";

    // ---- The last result ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(HasOutcome),
        nameof(ShowInstalledCallout),
        nameof(ShowOutcomeCallout),
        nameof(ShowActivity),
        nameof(InstalledTitle),
        nameof(InstalledMessage),
        nameof(OutcomeDetail),
        nameof(HasOutcomeDetail),
        nameof(ShowFixInSettings),
        nameof(ShowFinishOnSteam)
    )]
    public partial InstallOutcome? Outcome { get; private set; }

    public bool HasOutcome => Outcome is not null;
    public string? OutcomeDetail => Outcome?.Detail;
    public bool HasOutcomeDetail => !string.IsNullOrWhiteSpace(Outcome?.Detail);
    public bool ShowFixInSettings => Outcome?.FixInSettings == true;
    public bool ShowFinishOnSteam => Outcome?.FinishOnSteam == true;

    [ObservableProperty]
    public partial bool DetailsVisible { get; set; }

    /// <summary>Why the install buttons are greyed out, for their tooltip; null when they aren't.</summary>
    public string? StartBlockedReason =>
        _games.IsAnyRunning ? GameRunningReason
        : _runner.IsBusy ? Strings.FinishRunningOperation
        : IsPreparing ? "Wait for the checks to finish, or cancel them."
        : null;

    public string? AnomalyOnlyBlockedReason =>
        StartBlockedReason ?? (HasProfile ? null : "Needs a profile. Press Install GAMMA, or add one in Settings.");

    // ---- Choices ----

    [ObservableProperty]
    public partial bool SetupSteamAfter { get; set; } = true;

    [ObservableProperty]
    public partial bool AutoRetry { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeChipText))]
    public partial bool Minimal { get; set; }

    [ObservableProperty]
    public partial bool SkipExtractOnHashMatch { get; set; }

    [ObservableProperty]
    public partial bool SkipGithubDownloads { get; set; }

    [ObservableProperty]
    public partial bool UseAnomalyMirror { get; set; }

    [ObservableProperty]
    public partial bool UseGitRepoMirror { get; set; }

    [ObservableProperty]
    public partial bool PreserveUserLtx { get; set; } = true;

    [ObservableProperty]
    public partial bool PreserveMcm { get; set; } = true;

    /// <summary>Download threads for this run; empty uses the profile's setting.</summary>
    [ObservableProperty]
    public partial decimal? DownloadThreads { get; set; }

    public int MinDownloadThreads => CliProfile.MinDownloadThreads;
    public int MaxDownloadThreads => CliProfile.MaxDownloadThreads;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(IsOnlineSource),
        nameof(IsArchiveSource),
        nameof(IsExistingCacheSource),
        nameof(SkipExtractAllowed),
        nameof(SkipExtractTip)
    )]
    public partial InstallSource Source { get; set; }

    public bool IsOnlineSource
    {
        get => Source == InstallSource.Online;
        set
        {
            if (value)
            {
                Source = InstallSource.Online;
            }
        }
    }

    public bool IsArchiveSource
    {
        get => Source == InstallSource.OfflineArchive;
        set
        {
            if (value)
            {
                Source = InstallSource.OfflineArchive;
            }
        }
    }

    public bool IsExistingCacheSource
    {
        get => Source == InstallSource.ExistingCache;
        set
        {
            if (value)
            {
                Source = InstallSource.ExistingCache;
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArchivePathDisplay))]
    public partial string? ArchivePath { get; set; }

    public string ArchivePathDisplay => ArchivePath is { Length: > 0 } a ? InstallText.HomeRelative(a) : "No archive picked";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModPackMakerPathDisplay))]
    public partial string? ModPackMakerPath { get; set; }

    public string ModPackMakerPathDisplay =>
        ModPackMakerPath is { Length: > 0 } a ? InstallText.HomeRelative(a) : "No file picked";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModListPathDisplay))]
    public partial string? ModListPath { get; set; }

    public string ModListPathDisplay => ModListPath is { Length: > 0 } a ? InstallText.HomeRelative(a) : "No file picked";

    /// <summary>An offline install has no earlier extraction to compare archives with.</summary>
    public bool SkipExtractAllowed => Source == InstallSource.Online;

    public string SkipExtractTip =>
        SkipExtractAllowed
            ? "Don't extract archives again when they haven't changed since the last install. Faster for a reinstall."
            : "Off for offline installs: there's no earlier extraction to compare with, so every archive is extracted.";

    [ObservableProperty]
    public partial bool AdvancedExpanded { get; set; }

    public string AdvancedSummary =>
        InstallText.AdvancedSummary(HasProfile ? null : InstallRoot, Source, CurrentOptions());

    // ---- Page life ----

    public Task OnNavigatedToAsync(string? section)
    {
        Refresh();
        if (section == "advanced")
        {
            AdvancedExpanded = true;
        }
        return Task.CompletedTask;
    }

    // ---- Commands ----

    private bool CanStart() => StartBlockedReason is null;

    private bool CanStartWithProfile() => CanStart() && HasProfile;

    private bool CanCancelPreparing() => IsPreparing;

    private bool CanChangeLocation() => CanStart() && !HasProfile;

    /// <summary>The main button: create the profile if needed, install, then add to Steam.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task InstallAsync() => RunGammaAsync(resume: false, setupSteam: SetupSteamAfter);

    [RelayCommand(CanExecute = nameof(CanStartWithProfile))]
    private async Task ResumeAsync()
    {
        // Resumes with what the run started with, not with today's ticks.
        var saved = _resume.LoadRunOptions(_settings.ActiveProfile?.Gamma);
        await RunGammaAsync(resume: true, setupSteam: saved?.OneClick == true);
    }

    [RelayCommand(CanExecute = nameof(CanStartWithProfile))]
    private async Task DiscardAndStartOverAsync()
    {
        if (_settings.ActiveProfile is not { } p)
        {
            return;
        }
        var ok = await _dialogs.ConfirmAsync(
            "Start the install over?",
            "The record of what the last install finished is deleted, so every mod is checked and installed again. Archives already downloaded to the cache are reused.",
            "Discard and start over",
            danger: true
        );
        if (!ok)
        {
            return;
        }
        _resume.Delete(p.Gamma);
        OfflineArchiveService.DeleteLists(p.Gamma);
        _log.Append("Discarded the unfinished install; starting over.");
        Refresh();
        await RunGammaAsync(resume: false, setupSteam: SetupSteamAfter);
    }

    [RelayCommand(CanExecute = nameof(CanStartWithProfile))]
    private async Task ReinstallAsync()
    {
        var ok = await _dialogs.ConfirmAsync(
            "Reinstall GAMMA?",
            "Every mod is checked and installed again into the GAMMA folder. Archives already in the cache are reused, and your saves stay where they are.",
            "Reinstall"
        );
        if (ok)
        {
            await RunGammaAsync(resume: false, setupSteam: false);
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartWithProfile))]
    private async Task InstallAnomalyOnlyAsync()
    {
        if (_settings.ActiveProfile is not { } p)
        {
            return;
        }
        Outcome = null;
        if (DiskPreflightService.Validate(p) is { Count: > 0 } problems)
        {
            ShowProblem("Fix the folders first", string.Join(" ", problems));
            return;
        }
        var mirror = UseAnomalyMirror;
        var result = await _runner.RunAsync(
            "Anomaly install",
            (sp, ct) => _operations.InstallAnomalyAsync(sp, p, mirror, ct),
            OperationKind.AnomalyInstall,
            useAnomalyMirror: mirror
        );
        Outcome = InstallFlow.Map(InstallAction.AnomalyOnly, InstallPhase.Install, result, canResume: false);
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanCancelPreparing))]
    private void CancelPreparing() => _prepareCts?.Cancel();

    [RelayCommand]
    private void CancelRun() => _runner.Cancel();

    [RelayCommand(CanExecute = nameof(CanChangeLocation))]
    private async Task ChangeLocationAsync()
    {
        var picked = await _dialogs.PickFolderAsync("Choose where to install GAMMA", ExistingParent(InstallRoot));
        if (picked is not null)
        {
            InstallRoot = picked;
            Refresh();
        }
    }

    [RelayCommand]
    private void OpenFolderSettings() => _navigation.Navigate(PageKey.Settings, "profile");

    [RelayCommand]
    private void FixInSettings() => _navigation.Navigate(PageKey.Settings, "network");

    [RelayCommand]
    private void FinishOnSteam() => _navigation.Navigate(PageKey.Steam);

    [RelayCommand]
    private void GoToPlay() => _navigation.Navigate(PageKey.Home);

    [RelayCommand]
    private void CheckForUpdates() => _navigation.Navigate(PageKey.Updates);

    [RelayCommand]
    private void ToggleDetails() => DetailsVisible = !DetailsVisible;

    [RelayCommand]
    private async Task CopyDetailsAsync()
    {
        if (Outcome?.Detail is { } detail && !await _dialogs.CopyTextAsync(detail))
        {
            _log.Append(detail);
        }
    }

    [RelayCommand]
    private void DismissOutcome() => Outcome = null;

    [RelayCommand]
    private void Reveal(string? path)
    {
        var (ok, message) = _dialogs.Reveal(path);
        if (!ok)
        {
            ShowProblem("Couldn't open the folder", message);
        }
    }

    [RelayCommand]
    private async Task PickArchiveAsync()
    {
        var picked = await _dialogs.PickFileAsync(
            "Choose the offline archive",
            ArchivePath is { Length: > 0 } a ? Path.GetDirectoryName(a) : null,
            ".tar"
        );
        if (picked is not null)
        {
            ArchivePath = picked;
        }
    }

    [RelayCommand]
    private async Task PickModPackMakerListAsync()
    {
        var picked = await _dialogs.PickFileAsync(
            "Choose modpack_maker_list.txt",
            StartFolderFor(ModPackMakerPath),
            ".txt"
        );
        if (picked is not null)
        {
            ModPackMakerPath = picked;
        }
    }

    [RelayCommand]
    private async Task PickModListAsync()
    {
        var picked = await _dialogs.PickFileAsync("Choose modlist.txt", StartFolderFor(ModListPath), ".txt");
        if (picked is not null)
        {
            ModListPath = picked;
        }
    }

    // ---- The install run ----

    /// <summary>
    /// Checks the folders, the disks and (when asked) Steam, creates the profile if there is
    /// none, then installs GAMMA and adds it to Steam as one run.
    /// </summary>
    private async Task RunGammaAsync(bool resume, bool setupSteam)
    {
        if (!CanStart())
        {
            return;
        }
        Outcome = null;
        DetailsVisible = false;

        using var prepare = new CancellationTokenSource();
        _prepareCts = prepare;
        IsPreparing = true;
        RefreshCommands();
        Plan? plan;
        try
        {
            plan = await PrepareAsync(resume, setupSteam, prepare.Token);
        }
        catch (OperationCanceledException)
        {
            plan = null;
            Outcome = new InstallOutcome(
                InstallOutcomeKind.Cancelled,
                CalloutSeverity.Info,
                "Install not started",
                "You cancelled the checks, so nothing was downloaded or installed."
            );
        }
        finally
        {
            _prepareCts = null;
            IsPreparing = false;
            PreparingText = "";
            RefreshCommands();
        }
        if (plan is null)
        {
            return;
        }
        await RunPlanAsync(plan, resume);
    }

    /// <summary>Everything a run needs, decided before it starts.</summary>
    private sealed record Plan(
        CliProfile Profile,
        InstallRunOptions Options,
        string? ArchivePath,
        SteamSetupContext? Steam,
        string? SteamSkippedReason
    );

    /// <summary>The checks before a run; null (with the reason shown) when it shouldn't start.</summary>
    private async Task<Plan?> PrepareAsync(bool resume, bool setupSteam, CancellationToken ct)
    {
        var existing = _settings.ActiveProfile;
        var saved = resume ? _resume.LoadRunOptions(existing?.Gamma)?.Install : null;
        var options = saved ?? CurrentOptions();
        var archive = !resume && Source == InstallSource.OfflineArchive ? ArchivePath : null;

        if (!resume && SourceProblem() is { } sourceProblem)
        {
            AdvancedExpanded = true;
            ShowProblem("Choose the install files first", sourceProblem);
            return null;
        }
        if (resume && options.Offline && (!File.Exists(options.ModPackMakerPath) || !File.Exists(options.ModListPath)))
        {
            ShowProblem(
                "The lists this install used are gone",
                "The offline install can't continue without its modpack_maker_list.txt and modlist.txt. Discard it and start over."
            );
            return null;
        }

        while (true)
        {
            PreparingText = "Checking the folders and free space…";
            var candidate = existing ?? NewProfileShape(InstallRoot);
            var check = await _diskPreflight.CheckAsync(candidate, options.Minimal, measureExisting: true, ct);
            if (check.Problems.Count > 0)
            {
                ShowProblem("Fix the folders first", string.Join(" ", check.Problems));
                return null;
            }
            if (
                check.Warnings.Count > 0
                && !await _dialogs.ConfirmAsync(
                    "Install to this drive?",
                    string.Join("\n\n", check.Warnings),
                    "Install anyway"
                )
            )
            {
                return null;
            }
            // A resumed run has most of its files in place already; its estimate means little.
            if (resume || check.Shortfall is not { } shortDisk)
            {
                break;
            }
            var choice = await _dialogs.ChooseAsync(
                "Not enough free space",
                DiskPreflightService.DescribeShortfall(shortDisk),
                [
                    "Continue anyway",
                    existing is null ? "Pick another folder" : "Change folders",
                    "Cancel",
                ],
                defaultIndex: 1
            );
            if (choice == 0)
            {
                break;
            }
            if (choice != 1)
            {
                return null;
            }
            if (existing is not null)
            {
                OpenFolderSettings();
                return null;
            }
            var picked = await _dialogs.PickFolderAsync("Choose where to install GAMMA", ExistingParent(InstallRoot));
            if (picked is null)
            {
                return null;
            }
            InstallRoot = picked;
            Refresh();
        }
        ct.ThrowIfCancellationRequested();

        var p = existing ?? await CreateProfileAsync();
        if (p is null)
        {
            return null;
        }

        SteamSetupContext? steam = null;
        string? skipped = null;
        if (setupSteam)
        {
            PreparingText = "Checking Steam requirements…";
            var (ctx, problem) = await _steamPreflight.BuildContextForProfileAsync(p, ct);
            if (ctx is null && !resume)
            {
                Outcome = new InstallOutcome(
                    InstallOutcomeKind.Failed,
                    CalloutSeverity.Warning,
                    "Steam isn't ready",
                    $"{problem} Fix it, or untick \"Add to Steam when done\" and add GAMMA to Steam later."
                );
                return null;
            }
            // Don't hold a half-finished install hostage to a Steam prerequisite.
            steam = ctx;
            skipped = ctx is null ? problem : null;
        }
        return new Plan(p, options, archive, steam, skipped);
    }

    private async Task RunPlanAsync(Plan plan, bool resume)
    {
        var p = plan.Profile;
        var gamma = p.Gamma;
        var options = plan.Options;
        // Marked before the run: a closed window or a crash still leaves it behind, and Resume
        // then ends with Steam setup.
        if (plan.Steam is not null || plan.SteamSkippedReason is not null)
        {
            _resume.MarkOneClick(gamma);
        }
        else
        {
            _resume.ClearOneClick(gamma);
        }

        var phase = plan.ArchivePath is null ? InstallPhase.Install : InstallPhase.Archive;
        IReadOnlyList<string> steamWarnings = [];
        var result = await _runner.RunAsync(
            resume ? "Resume install" : "Install GAMMA",
            async (sp, ct) =>
            {
                if (plan.ArchivePath is { } archive)
                {
                    options = await UnpackArchiveAsync(archive, p, options, ct);
                }
                phase = InstallPhase.Install;
                await Dispatcher.UIThread.InvokeAsync(() => _progress.SetStage("Downloading and installing GAMMA"));
                await _operations.FullInstallAsync(sp, p, options, resume, ct);
                if (plan.Steam is { } steam)
                {
                    if (!File.Exists(steam.Mo2Exe))
                    {
                        throw new FileNotFoundException(
                            $"The install finished but {steam.Mo2Exe} is missing, so GAMMA can't be added to Steam."
                        );
                    }
                    phase = InstallPhase.Steam;
                    steamWarnings = await AddToSteamAsync(steam, ct);
                }
            },
            OperationKind.Install,
            options.DownloadThreads,
            useAnomalyMirror: options.UseAnomalyMirror,
            useGitRepoMirror: options.UseGitRepoMirror,
            summarize: r => InstallFlow.Summarize(phase, r, plan.Steam?.AppName, plan.SteamSkippedReason)
        );

        var canResume = _resume.Find(gamma) is not null;
        if (!canResume)
        {
            _resume.DeleteRunOptionsIfOrphaned(gamma);
            OfflineArchiveService.DeleteLists(gamma);
        }
        Outcome = InstallFlow.Map(
            InstallAction.Gamma,
            phase,
            result,
            canResume,
            plan.Steam?.AppName,
            plan.SteamSkippedReason,
            steamWarnings
        );
        Refresh();
    }

    /// <summary>Unpacks the offline archive into the cache; the options then point at its lists.</summary>
    private async Task<InstallRunOptions> UnpackArchiveAsync(
        string archive,
        CliProfile p,
        InstallRunOptions options,
        CancellationToken ct
    )
    {
        var name = Path.GetFileName(archive);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _progress.SetStage("Unpacking the offline archive");
            _progress.ReportRow(name, "Unpack", 0, "Reading the archive", RowState.Active);
        });
        var lastPercent = -1;
        var result = await _offlineArchive.ExtractAsync(
            archive,
            p.Cache,
            OfflineArchiveService.ListsDirFor(p.Gamma),
            fraction =>
            {
                var percent = (int)(fraction * 100);
                if (Interlocked.Exchange(ref lastPercent, percent) == percent)
                {
                    return;
                }
                Dispatcher.UIThread.Post(() =>
                {
                    _progress.ReportRow(name, "Unpack", fraction, $"{percent}%", RowState.Active);
                    _progress.ReportOverall(fraction, "Unpacking the offline archive");
                });
            },
            ct
        );
        if (result.ModPackMakerListPath is null || result.ModListPath is null)
        {
            var missing = result.ModPackMakerListPath is null
                ? OfflineArchiveService.ModPackMakerListFileName
                : OfflineArchiveService.ModListFileName;
            throw new OfflineArchiveException(
                $"{name} has no {missing} in it. Pick the archive made with the offline install guide."
            );
        }
        _log.Append($"Unpacked {name}: {result.Extracted} files extracted, {result.Skipped} already in the cache.");
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            // A fresh start for the install's own progress, keeping the archive's row.
            _progress.Begin(OperationKind.Install);
            _progress.ReportRow(
                name,
                "Unpack",
                1,
                $"{result.Extracted} unpacked, {result.Skipped} already there",
                RowState.Done
            );
        });
        return options with
        {
            Offline = true,
            SkipExtractOnHashMatch = false,
            ModPackMakerPath = result.ModPackMakerListPath,
            ModListPath = result.ModListPath,
        };
    }

    /// <returns>What finished but needs the player's attention.</returns>
    private async Task<IReadOnlyList<string>> AddToSteamAsync(SteamSetupContext steam, CancellationToken ct)
    {
        _log.Append("Install finished. Adding GAMMA to Steam.");
        var steps = SteamIntegrationService.StepNames;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _progress.SetStage("Adding GAMMA to Steam");
            foreach (var step in steps)
            {
                _progress.ReportRow(step, "Steam", 0, "", RowState.Queued);
            }
            _progress.ReportOverall(0, "Adding GAMMA to Steam");
        });
        var result = await _steamIntegration.RunAsync(
            steam,
            (index, state, detail) =>
                Dispatcher.UIThread.Post(() =>
                {
                    // Skipped ("Already done") and Warning steps finished; their detail says how.
                    var rowState = state switch
                    {
                        StepState.Running => RowState.Active,
                        StepState.Failed => RowState.Failed,
                        StepState.Pending => RowState.Queued,
                        _ => RowState.Done,
                    };
                    _progress.ReportRow(steps[index], "Steam", null, detail, rowState);
                    var done = state == StepState.Running ? index : index + 1;
                    _progress.ReportOverall((double)done / steps.Length, $"Step {Math.Min(index + 1, steps.Length)} of {steps.Length}");
                }),
            ct
        );
        _log.Append($"GAMMA is in Steam as \"{steam.AppName}\".");
        return result.Warnings;
    }

    /// <summary>Adds the default profile under <see cref="InstallRoot"/> and saves it.</summary>
    private async Task<CliProfile?> CreateProfileAsync()
    {
        if (_settings.IsReadOnly)
        {
            ShowProblem("Can't create a profile", Strings.SettingsReadOnly);
            return null;
        }
        var p = _settings.CreateDefaultProfile(InstallRoot, makeActive: true);
        try
        {
            await _settings.SaveAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SettingsReadOnlyException)
        {
            ShowProblem("Couldn't save the new profile", e.Message);
            return null;
        }
        _log.Append($"Created profile {p.ProfileName}: Anomaly {p.Anomaly}, GAMMA {p.Gamma}, cache {p.Cache}");
        return p;
    }

    /// <summary>Why the chosen install source can't be used yet, or null.</summary>
    private string? SourceProblem() =>
        Source switch
        {
            InstallSource.OfflineArchive when string.IsNullOrWhiteSpace(ArchivePath) =>
                "Pick the offline archive (.tar) under Advanced, or switch back to downloading.",
            InstallSource.OfflineArchive when !File.Exists(ArchivePath) =>
                $"{InstallText.HomeRelative(ArchivePath!)} doesn't exist anymore. Pick the archive again.",
            InstallSource.ExistingCache when !File.Exists(ModPackMakerPath) || !File.Exists(ModListPath) =>
                "Pick both modpack_maker_list.txt and modlist.txt under Advanced to install from the cache.",
            _ => null,
        };

    private void ShowProblem(string title, string message) =>
        Outcome = new InstallOutcome(InstallOutcomeKind.Failed, CalloutSeverity.Danger, title, message);

    // ---- Options ----

    /// <summary>The choices on the page as run options (the offline archive is resolved when it's unpacked).</summary>
    private InstallRunOptions CurrentOptions()
    {
        var fromCache = Source == InstallSource.ExistingCache;
        return new InstallRunOptions(
            Minimal,
            SkipGithubDownloads,
            SkipExtractAllowed && SkipExtractOnHashMatch,
            PreserveUserLtx,
            PreserveMcm,
            UseAnomalyMirror,
            UseGitRepoMirror,
            AutoRetry,
            fromCache ? ModPackMakerPath : null,
            fromCache ? ModListPath : null,
            Offline: fromCache,
            DownloadThreads is { } t ? (int)t : null
        );
    }

    private void RestoreOptions()
    {
        if (_guiSettings.Current.LastInstallOptions is not { } o)
        {
            return;
        }
        _restoring = true;
        try
        {
            Minimal = o.Minimal;
            SkipGithubDownloads = o.SkipGithubDownloads;
            SkipExtractOnHashMatch = o.SkipExtractOnHashMatch;
            PreserveUserLtx = o.PreserveUserLtx;
            PreserveMcm = o.PreserveMcm;
            UseAnomalyMirror = o.UseAnomalyMirror;
            UseGitRepoMirror = o.UseGitRepoMirror;
            AutoRetry = o.AutoRetry;
            DownloadThreads = o.DownloadThreads is { } t
                ? Math.Clamp(t, CliProfile.MinDownloadThreads, CliProfile.MaxDownloadThreads)
                : null;
            ModPackMakerPath = o.ModPackMakerPath;
            ModListPath = o.ModListPath;
            Source = o.Offline ? InstallSource.ExistingCache : InstallSource.Online;
        }
        finally
        {
            _restoring = false;
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        switch (e.PropertyName)
        {
            case nameof(Minimal)
            or nameof(SkipGithubDownloads)
            or nameof(SkipExtractOnHashMatch)
            or nameof(PreserveUserLtx)
            or nameof(PreserveMcm)
            or nameof(UseAnomalyMirror)
            or nameof(UseGitRepoMirror)
            or nameof(AutoRetry)
            or nameof(DownloadThreads)
            or nameof(ModPackMakerPath)
            or nameof(ModListPath)
            or nameof(Source):
                OnPropertyChanged(nameof(AdvancedSummary));
                if (!_restoring)
                {
                    _guiSettings.Current.LastInstallOptions = CurrentOptions();
                    _ = SaveGuiSettingsAsync();
                }
                break;
            case nameof(AdvancedExpanded):
                if (_guiSettings.Current.InstallAdvancedExpanded != AdvancedExpanded)
                {
                    _guiSettings.Current.InstallAdvancedExpanded = AdvancedExpanded;
                    _ = SaveGuiSettingsAsync();
                }
                break;
        }
    }

    partial void OnSourceChanged(InstallSource value)
    {
        if (value == InstallSource.ExistingCache && _settings.ActiveProfile is { } p)
        {
            // The lists the last install used, when they're still there.
            var profileDir = Path.Join(p.Gamma, "profiles", p.Mo2Profile);
            if (string.IsNullOrWhiteSpace(ModPackMakerPath) && Path.Join(profileDir, OfflineArchiveService.ModPackMakerListFileName) is var mpm && File.Exists(mpm))
            {
                ModPackMakerPath = mpm;
            }
            if (string.IsNullOrWhiteSpace(ModListPath) && Path.Join(profileDir, OfflineArchiveService.ModListFileName) is var ml && File.Exists(ml))
            {
                ModListPath = ml;
            }
        }
    }

    partial void OnMinimalChanged(bool value) => RefreshFreeSpace();

    private async Task SaveGuiSettingsAsync()
    {
        try
        {
            await _guiSettings.SaveAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Append($"Couldn't save the install choices: {e.Message}");
        }
    }

    // ---- Refresh ----

    private void OnRunnerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(OperationRunner.IsBusy) or nameof(OperationRunner.CurrentKind))
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        var p = _settings.ActiveProfile;
        HasProfile = p is not null;
        var folders = p is null ? InstallFolders.Under(InstallRoot) : InstallFolders.Of(p);
        AnomalyPath = folders.Anomaly;
        GammaPath = folders.Gamma;
        CachePath = folders.Cache;
        OnPropertyChanged(nameof(AnomalyPathDisplay));
        OnPropertyChanged(nameof(GammaPathDisplay));
        OnPropertyChanged(nameof(CachePathDisplay));
        OnPropertyChanged(nameof(AdvancedSummary));

        var pending = _resume.Find(p?.Gamma);
        // An unfinished update is the Updates page's to offer.
        var hasResume = pending?.Command == ResumeService.FullInstallCommand;
        ResumeDescription = hasResume
            ? InstallText.ResumeDescription(_resume.LoadRunOptions(p!.Gamma), TimeZoneInfo.Local)
            : "";
        var state = _installState.Current;
        InstalledText = state.GammaCommitShort is { } commit
            ? state.GammaCommitDate is { } date
                ? $"Version {commit} from {date.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}, in {GammaPathDisplay}."
                : $"Version {commit}, in {GammaPathDisplay}."
            : $"In {GammaPathDisplay}.";
        var running = _runner.IsBusy && _runner.CurrentKind is OperationKind.Install or OperationKind.AnomalyInstall;
        HeroState = InstallFlow.SelectHero(running, hasResume, p is not null && state.GammaInstalled);
        RefreshFreeSpace();
        RefreshCommands();
    }

    private void RefreshFreeSpace()
    {
        var target = GammaPath;
        if (string.IsNullOrEmpty(target) || !Path.IsPathRooted(target))
        {
            FreeSpaceText = "";
            FreeSpaceShort = false;
            LocationWarning = null;
            return;
        }
        var mount = _disk.GetMount(target);
        var free = _disk.GetFreeBytes(target);
        FreeSpaceText = free is { } f
            ? $"{DiskInfoService.FormatBytes(f)} free on {InstallText.HomeRelative(mount?.MountPoint ?? target)}"
            : "";
        FreeSpaceShort = free is { } bytes && bytes < DiskPreflightService.EstimateTotal(Minimal);
        LocationWarning = mount is null ? null : DiskPreflightService.FilesystemWarning(mount);
    }

    private void RefreshCommands()
    {
        OnPropertyChanged(nameof(StartBlockedReason));
        OnPropertyChanged(nameof(AnomalyOnlyBlockedReason));
        InstallCommand.NotifyCanExecuteChanged();
        ResumeCommand.NotifyCanExecuteChanged();
        DiscardAndStartOverCommand.NotifyCanExecuteChanged();
        ReinstallCommand.NotifyCanExecuteChanged();
        InstallAnomalyOnlyCommand.NotifyCanExecuteChanged();
        ChangeLocationCommand.NotifyCanExecuteChanged();
        CancelPreparingCommand.NotifyCanExecuteChanged();
    }

    private static CliProfile NewProfileShape(string root)
    {
        var folders = InstallFolders.Under(root);
        return new CliProfile { Anomaly = folders.Anomaly, Gamma = folders.Gamma, Cache = folders.Cache };
    }

    /// <summary>The nearest folder that exists, so a picker can open there.</summary>
    private static string? ExistingParent(string? path)
    {
        while (!string.IsNullOrEmpty(path) && !Directory.Exists(path))
        {
            path = Path.GetDirectoryName(path);
        }
        return string.IsNullOrEmpty(path) ? null : path;
    }

    private string? StartFolderFor(string? current) =>
        current is { Length: > 0 } c ? Path.GetDirectoryName(c) : ExistingParent(_settings.ActiveProfile?.Gamma);

    private readonly OperationRunner _runner;
    private readonly SettingsService _settings;
    private readonly GuiSettingsService _guiSettings;
    private readonly LogService _log;
    private readonly ProgressTracker _progress;
    private readonly GammaOperations _operations;
    private readonly SteamPreflightService _steamPreflight;
    private readonly SteamIntegrationService _steamIntegration;
    private readonly ResumeService _resume;
    private readonly InstallStateService _installState;
    private readonly GameProcessService _games;
    private readonly DiskInfoService _disk;
    private readonly DiskPreflightService _diskPreflight;
    private readonly OfflineArchiveService _offlineArchive;
    private readonly NavigationService _navigation;
    private readonly IDialogService _dialogs;
    private CancellationTokenSource? _prepareCts;
    private bool _restoring;
}
