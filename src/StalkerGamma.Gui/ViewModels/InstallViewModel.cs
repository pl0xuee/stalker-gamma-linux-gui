using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.ViewModels;

public partial class InstallViewModel : ViewModelBase, IPageViewModel
{
    /// <summary>Per-mod progress of the running (or last) operation.</summary>
    public ObservableCollection<ModProgressRow> ModRows => _progress.Rows;

    [ObservableProperty]
    public partial bool Minimal { get; set; }

    [ObservableProperty]
    public partial bool Offline { get; set; }

    [ObservableProperty]
    public partial bool SkipGithubDownloads { get; set; }

    [ObservableProperty]
    public partial bool SkipExtractOnHashMatch { get; set; }

    [ObservableProperty]
    public partial bool PreserveUserSettings { get; set; } = true;

    [ObservableProperty]
    public partial bool PreserveMcmSettings { get; set; } = true;

    [ObservableProperty]
    public partial string? ModPackMakerPath { get; set; }

    [ObservableProperty]
    public partial string? ModListPath { get; set; }

    [ObservableProperty]
    public partial string CheckResultText { get; set; } = "";

    [ObservableProperty]
    public partial bool SetupSteamAfter { get; set; } = true;

    /// <summary>On a dropped connection, wait and resume instead of failing the whole install.</summary>
    [ObservableProperty]
    public partial bool AutoRetryNetworkErrors { get; set; } = true;

    /// <summary>Experimental: pull the repacked Anomaly archive (extracts faster), falling back to ModDB.</summary>
    [ObservableProperty]
    public partial bool UseAnomalyMirror { get; set; }

    /// <summary>A previous full install failed and left a resume file behind.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResume))]
    public partial string ResumeText { get; set; } = "";

    public bool HasResume => !string.IsNullOrEmpty(ResumeText);

    /// <summary>Bound by the view to grey out actions while an operation runs.</summary>
    public OperationRunner Runner => _runner;

    public InstallViewModel(
        OperationRunner runner,
        SettingsService settings,
        AnomalyService anomalyService,
        LogService log,
        ProgressTracker progress,
        GammaOperations operations,
        SteamPreflightService steamPreflight,
        SteamIntegrationService steamIntegration,
        ResumeService resume,
        IDialogService dialogs
    )
    {
        _runner = runner;
        _resume = resume;
        _settings = settings;
        _anomalyService = anomalyService;
        _log = log;
        _progress = progress;
        _operations = operations;
        _steamPreflight = steamPreflight;
        _steamIntegration = steamIntegration;
        _dialogs = dialogs;

        // A run that fails leaves resume.txt behind; one that succeeds removes it.
        runner.Completed += (_, _) => Dispatcher.UIThread.Post(RefreshResume);
    }

    public Task OnNavigatedToAsync(string? section)
    {
        RefreshProfilePaths();
        return Task.CompletedTask;
    }

    public string AnomalyPath => _settings.ActiveProfile?.Anomaly ?? "(no active profile)";
    public string GammaPath => _settings.ActiveProfile?.Gamma ?? "(no active profile)";
    public string CachePath => _settings.ActiveProfile?.Cache ?? "(no active profile)";
    public bool HasActiveProfile => _settings.ActiveProfile is not null;

    public void RefreshProfilePaths()
    {
        OnPropertyChanged(nameof(AnomalyPath));
        OnPropertyChanged(nameof(GammaPath));
        OnPropertyChanged(nameof(CachePath));
        OnPropertyChanged(nameof(HasActiveProfile));
        RefreshResume();
    }

    private void RefreshResume()
    {
        var pending = _resume.Find(_settings.ActiveProfile?.Gamma);
        // An unfinished update is the Updates page's to offer.
        _resumeIsFullInstall = pending?.Command == ResumeService.FullInstallCommand;
        _resumeIsOneClick = _resumeIsFullInstall && _resume.IsOneClick(_settings.ActiveProfile?.Gamma);
        ResumeText = !_resumeIsFullInstall ? ""
            : _resumeIsOneClick
                ? "The last one-click install did not finish. Resume skips everything that already completed, then sets up Steam."
            : "The last install did not finish. Resume skips everything that already completed.";
    }

    [RelayCommand]
    private async Task ResumeInstallAsync()
    {
        if (!_resumeIsFullInstall)
        {
            return;
        }
        if (_resumeIsOneClick)
        {
            // The marker records that this run was meant to end in Steam setup.
            await RunOneClickAsync(resume: true, setupSteam: true);
            return;
        }
        await RunFullInstallAsync(resume: true);
    }

    [RelayCommand]
    private void DiscardResume()
    {
        if (_settings.ActiveProfile is { } p)
        {
            _resume.Delete(p.Gamma);
        }
        RefreshResume();
    }

    [RelayCommand]
    private Task FullInstallAsync() => RunFullInstallAsync(resume: false);

    private async Task RunFullInstallAsync(bool resume)
    {
        var p = _settings.ActiveProfile;
        if (p is null)
        {
            _log.Append(Strings.NoActiveProfile);
            return;
        }
        if (!ValidateInstallInputs(p))
        {
            return;
        }
        // Don't wipe the live progress table if a run is already going (the runner would
        // reject this click anyway).
        if (_runner.IsBusy)
        {
            return;
        }
        if (!resume)
        {
            // A fresh plain install replaces any interrupted one-click run.
            _resume.ClearOneClick(p.Gamma);
        }
        var options = OptionsFor(p, resume);

        await _runner.RunAsync(
            resume ? "Resume install" : "Full install",
            (sp, ct) => _operations.FullInstallAsync(sp, p, options, resume, ct),
            OperationKind.Install,
            options.DownloadThreads,
            useAnomalyMirror: options.UseAnomalyMirror,
            useGitRepoMirror: options.UseGitRepoMirror
        );
    }

    /// <summary>A resumed run continues with the choices it started with, not today's ticks.</summary>
    private InstallRunOptions OptionsFor(Models.CliProfile p, bool resume) =>
        (resume ? _resume.LoadRunOptions(p.Gamma)?.Install : null)
        ?? new InstallRunOptions(
            Minimal,
            SkipGithubDownloads,
            SkipExtractOnHashMatch,
            PreserveUserSettings,
            PreserveMcmSettings,
            UseAnomalyMirror,
            UseGitRepoMirror: false,
            AutoRetryNetworkErrors,
            NullIfEmpty(ModPackMakerPath),
            NullIfEmpty(ModListPath),
            Offline,
            DownloadThreads: null
        );

    /// <summary>Fail before the download starts, not 30GB in.</summary>
    private bool ValidateInstallInputs(Models.CliProfile p)
    {
        // Relative paths resolve against the AppImage's arbitrary launch CWD — a CLI-written
        // settings.json still carries relative defaults like "gamma/anomaly".
        if (p.InvalidPathFields() is { Count: > 0 } bad)
        {
            CheckResultText = $"{string.Join(", ", bad)} must be a full folder path, starting with /. Fix it in Settings.";
            _log.Append(CheckResultText);
            return false;
        }
        if (Offline && (string.IsNullOrWhiteSpace(ModPackMakerPath) || string.IsNullOrWhiteSpace(ModListPath)))
        {
            CheckResultText = "Offline install needs both modpack_maker_list and modlist.txt paths.";
            _log.Append(CheckResultText);
            return false;
        }
        return true;
    }

    /// <summary>One click: default profile if needed → full install → Steam setup.</summary>
    [RelayCommand]
    private Task OneClickInstallAsync() => RunOneClickAsync(resume: false, SetupSteamAfter);

    private async Task RunOneClickAsync(bool resume, bool setupSteam)
    {
        var p = _settings.ActiveProfile;
        if (p is null)
        {
            p = _settings.CreateDefaultProfile(SettingsService.DefaultInstallRoot, makeActive: true);
            await _settings.SaveAsync();
            RefreshProfilePaths();
            _log.Append(
                $"Created default profile '{p.ProfileName}' (Anomaly: {p.Anomaly}, GAMMA: {p.Gamma})"
            );
        }

        if (!ValidateInstallInputs(p))
        {
            return;
        }

        SteamSetupContext? steamCtx = null;
        if (setupSteam)
        {
            var (ctx, problem) = await _steamPreflight.BuildContextForProfileAsync(p, CancellationToken.None);
            if (ctx is null && !resume)
            {
                CheckResultText = $"Steam setup blocked: {problem}";
                _log.Append($"Cannot set up Steam: {problem}");
                _log.Append("Fix the issue or untick 'Set up Steam afterwards', then retry.");
                return;
            }
            if (ctx is null)
            {
                // Don't hold 40 GB of progress hostage to a Steam prerequisite.
                _log.Append(
                    $"Steam setup isn't possible right now ({problem}). Resuming the install only; run it from the Steam page afterwards."
                );
            }
            steamCtx = ctx;
        }

        if (_runner.IsBusy)
        {
            return;
        }
        var gamma = p.Gamma;
        // Marked before the run: the engine writes resume.txt as it goes, so a closed window,
        // crash or power cut still leaves both behind and Resume finishes with Steam setup.
        // GammaOperations removes it when the install phase succeeds.
        if (setupSteam)
        {
            _resume.MarkOneClick(gamma);
        }
        else
        {
            _resume.ClearOneClick(gamma);
        }

        CheckResultText = "";
        var options = OptionsFor(p, resume);
        var result = await _runner.RunAsync(
            resume ? "Resume one-click install" : "One-click install",
            async (sp, ct) =>
            {
                await _operations.FullInstallAsync(sp, p, options, resume, ct);
                if (steamCtx is not null)
                {
                    if (!File.Exists(steamCtx.Mo2Exe))
                    {
                        throw new FileNotFoundException(
                            $"Install finished but {steamCtx.Mo2Exe} does not exist — skipping Steam setup."
                        );
                    }
                    _log.Append("Install finished — starting Steam setup");
                    await _steamIntegration.RunAsync(steamCtx, ReportSteamStep, ct);
                    _log.Append(
                        $"All done! Launch '{steamCtx.AppName}' from your Steam library to play."
                    );
                }
            },
            OperationKind.Install,
            options.DownloadThreads,
            useAnomalyMirror: options.UseAnomalyMirror,
            useGitRepoMirror: options.UseGitRepoMirror
        );
        var interrupted = result.Outcome != OperationOutcome.Succeeded && _resume.Find(gamma) is not null;
        if (!interrupted)
        {
            // Failed before any progress was saved: don't leave a marker that a later, unrelated
            // resume.txt (e.g. from the CLI) would pick up.
            _resume.ClearOneClick(gamma);
        }
        RefreshResume();
        CheckResultText = result.Outcome switch
        {
            OperationOutcome.Succeeded when steamCtx is not null =>
                $"All done! Open Steam and press Play on '{steamCtx.AppName}'.",
            OperationOutcome.Succeeded => "Install finished. Use the Steam page to add GAMMA to Steam.",
            _ when interrupted =>
                "The install stopped before finishing. Press Resume above to continue where it left off.",
            OperationOutcome.Cancelled => "Install cancelled.",
            _ => $"Install failed: {result.Friendly?.Title}. {result.Friendly?.Message} {Strings.SeeLogForDetails}",
        };
    }

    private void ReportSteamStep(int index, StepState state, string detail)
    {
        var name = SteamIntegrationService.StepNames[index];
        _log.Append(
            state switch
            {
                StepState.Running => $"Steam setup: {name}…",
                StepState.Ok => $"Steam setup: {name} done",
                _ => $"Steam setup: {name} FAILED — {detail}",
            }
        );
    }

    [RelayCommand]
    private async Task AnomalyInstallAsync()
    {
        var p = _settings.ActiveProfile;
        if (p is null)
        {
            _log.Append(Strings.NoActiveProfile);
            return;
        }
        if (!ValidateInstallInputs(p))
        {
            return;
        }
        await _runner.RunAsync(
            "Anomaly install",
            (sp, ct) => _operations.InstallAnomalyAsync(sp, p, UseAnomalyMirror, ct),
            OperationKind.AnomalyInstall,
            useAnomalyMirror: UseAnomalyMirror
        );
    }

    [RelayCommand]
    private async Task CheckAnomalyAsync()
    {
        var p = _settings.ActiveProfile;
        if (p is null)
        {
            _log.Append(Strings.NoActiveProfile);
            return;
        }
        CheckResultText = "Checking…";
        var result = await _runner.RunAsync(
            "Anomaly verification",
            async (_, ct) =>
            {
                // Hashing a few GB takes a while; report whole-percent steps only so the UI
                // thread isn't flooded with one post per file.
                var lastPct = -1;
                var check = await _anomalyService.CheckAsync(
                    p.Anomaly,
                    onProgress: fraction =>
                    {
                        var pct = (int)(fraction * 100);
                        if (pct == lastPct)
                        {
                            return;
                        }
                        lastPct = pct;
                        Dispatcher.UIThread.Post(() => CheckResultText = $"Checking… {pct}%");
                    },
                    cancellationToken: ct
                );
                Dispatcher.UIThread.Post(() =>
                {
                    CheckResultText =
                        $"OK: {check.Ok}, corrupt: {check.Corrupt.Count}, missing: {check.Missing.Count}";
                });
                foreach (var f in check.Corrupt)
                {
                    _log.Append($"CORRUPT: {f}");
                }
                foreach (var f in check.Missing)
                {
                    _log.Append($"MISSING: {f}");
                }
            },
            OperationKind.Maintenance,
            usesEngine: false
        );
        if (result.Outcome != OperationOutcome.Succeeded)
        {
            CheckResultText = "Check failed — see log";
        }
    }

    [RelayCommand]
    private void PurgeShaderCache()
    {
        var p = _settings.ActiveProfile;
        if (p is null)
        {
            return;
        }
        try
        {
            _log.Append(
                _anomalyService.PurgeShaderCache(p.Anomaly)
                    ? "Shader cache deleted"
                    : "Shader cache not found"
            );
        }
        catch (Exception e)
        {
            _log.Append($"Could not purge shader cache: {e.Message}");
        }
    }

    [RelayCommand]
    private void DeleteReshade()
    {
        var p = _settings.ActiveProfile;
        if (p is null)
        {
            return;
        }
        try
        {
            var deleted = _anomalyService.DeleteReshade(p.Anomaly);
            _log.Append(deleted.Count > 0 ? $"Deleted: {string.Join(", ", deleted)}" : "No ReShade files found");
        }
        catch (Exception e)
        {
            _log.Append($"Could not delete ReShade: {e.Message}");
        }
    }

    [RelayCommand]
    private async Task BrowseOfflineListAsync(string? which)
    {
        if (which == "ModPackMaker")
        {
            var picked = await _dialogs.PickFileAsync(
                "Select modpack_maker_list.txt",
                ModPackMakerPath ?? _settings.ActiveProfile?.Cache,
                ".txt"
            );
            if (picked is not null)
            {
                ModPackMakerPath = picked;
            }
        }
        else
        {
            var picked = await _dialogs.PickFileAsync(
                "Select modlist.txt",
                ModListPath ?? _settings.ActiveProfile?.Gamma,
                ".txt"
            );
            if (picked is not null)
            {
                ModListPath = picked;
            }
        }
    }

    [RelayCommand]
    private void OpenGammaFolder()
    {
        var (ok, message) = _dialogs.Reveal(_settings.ActiveProfile?.Gamma);
        if (!ok)
        {
            CheckResultText = message;
        }
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private readonly OperationRunner _runner;
    private readonly ResumeService _resume;
    private bool _resumeIsFullInstall;
    private bool _resumeIsOneClick;
    private readonly SettingsService _settings;
    private readonly AnomalyService _anomalyService;
    private readonly LogService _log;
    private readonly ProgressTracker _progress;
    private readonly GammaOperations _operations;
    private readonly SteamPreflightService _steamPreflight;
    private readonly SteamIntegrationService _steamIntegration;
    private readonly IDialogService _dialogs;
}
