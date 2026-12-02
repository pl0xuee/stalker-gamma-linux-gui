using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Stalker.Gamma.Extensions;
using Stalker.Gamma.GammaInstallerServices.GammaInstaller;
using Stalker.Gamma.Models;
using Stalker.Gamma.Services;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.ViewModels;

public sealed record UpdateRow(string Status, string AddonName, string OldVersion, string NewVersion);

public partial class UpdatesViewModel : ViewModelBase
{
    public ObservableCollection<UpdateRow> Updates { get; } = [];

    [ObservableProperty]
    public partial string SummaryText { get; set; } = "Press Check to look for updates.";

    [ObservableProperty]
    public partial bool Minimal { get; set; }

    [ObservableProperty]
    public partial bool PreserveUserSettings { get; set; } = true;

    [ObservableProperty]
    public partial bool PreserveMcmSettings { get; set; } = true;

    /// <summary>A previous update failed and left a resume file behind.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResume))]
    public partial string ResumeText { get; set; } = "";

    public bool HasResume => !string.IsNullOrEmpty(ResumeText);

    /// <summary>Bound by the view to grey out actions while an operation runs.</summary>
    public OperationRunner Runner => _runner;

    public UpdatesViewModel(
        OperationRunner runner,
        SettingsService settings,
        GetRemoteGitRepoCommit getRemoteGitRepoCommit,
        LogService log,
        ResumeService resume
    )
    {
        _resume = resume;
        _runner = runner;
        _settings = settings;
        _getRemoteGitRepoCommit = getRemoteGitRepoCommit;
        _log = log;
        runner.Completed += (_, _) => Dispatcher.UIThread.Post(RefreshResume);
    }

    public void RefreshResume()
    {
        var pending = _resume.Find(_settings.ActiveProfile?.Gamma);
        _resumeIsUpdate = pending?.Command == ResumeService.UpdateApplyCommand;
        ResumeText = _resumeIsUpdate
            ? "The last update did not finish. Resume skips everything that already completed."
            : "";
    }

    [RelayCommand]
    private async Task ResumeUpdateAsync()
    {
        if (_resumeIsUpdate)
        {
            await RunApplyAsync(resume: true);
        }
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
    private async Task CheckAsync()
    {
        var p = _settings.ActiveProfile;
        if (p is null)
        {
            _log.Append("No active profile — create one in Settings first.");
            return;
        }
        if (_runner.IsBusy)
        {
            return;
        }
        Updates.Clear();
        SummaryText = "Checking…";
        var result = await _runner.RunAsync(
            "Update check",
            async (sp, ct) =>
            {
                var installer = sp.GetRequiredService<IGammaInstaller>();
                var gitService = sp.GetRequiredService<GitService>();
                var updateArgs = GammaInstallerArgs
                    .Create(p.Anomaly, p.Gamma, p.Cache)
                    .WithCancellationToken(ct)
                    .WithMo2Profile(p.Mo2Profile)
                    .Build();
                var diffed = await installer.DiffAddonRecordsAsync(updateArgs);

                var localGitRepoDiffs = await GetLocalGitRepoDiffsAsync(gitService, p.Gamma, ct);
                var diffs = diffed
                    .LocalRecords.Diff(diffed.OnlineRecords)
                    .Concat(localGitRepoDiffs)
                    .ToList();

                Dispatcher.UIThread.Post(() =>
                {
                    foreach (var diff in diffs)
                    {
                        Updates.Add(
                            new UpdateRow(
                                diff.DiffType.ToString(),
                                diff.NewListRecord?.AddonName
                                    ?? diff.OldListRecord?.AddonName
                                    ?? diff.NewListRecord?.DlLink
                                    ?? "N/A",
                                diff.OldListRecord?.ZipName ?? "—",
                                diff.NewListRecord?.ZipName ?? "—"
                            )
                        );
                    }
                    SummaryText = diffs.Count > 0
                        ? $"{diffs.Count} update(s) available"
                        : "No updates found";
                });
            }
        );
        if (result.Outcome != OperationOutcome.Succeeded)
        {
            SummaryText = "Check failed — see log";
        }
    }

    [RelayCommand]
    private Task ApplyAsync() => RunApplyAsync(resume: false);

    private async Task RunApplyAsync(bool resume)
    {
        var p = _settings.ActiveProfile;
        if (p is null)
        {
            _log.Append("No active profile — create one in Settings first.");
            return;
        }
        // Applying on top of a half-finished install would delete its resume.txt and report
        // "Updates applied" on a broken GAMMA.
        if (!resume && _resume.Find(p.Gamma)?.Command == ResumeService.FullInstallCommand)
        {
            SummaryText =
                "An unfinished install was found. Finish it first: go to the Install page and press Resume.";
            _log.Append(SummaryText);
            return;
        }
        var gamma = p.Gamma;
        var result = await _runner.RunAsync(
            resume ? "Resume update" : "Update apply",
            async (sp, ct) =>
            {
                var installer = sp.GetRequiredService<IGammaInstaller>();
                var settings = sp.GetRequiredService<StalkerGammaSettings>();
                var resumeState = await _resume.LoadAsync(
                    resume,
                    gamma,
                    ResumeService.UpdateApplyCommand,
                    ct
                );
                var updateArgs = GammaInstallerArgs
                    .Create(p.Anomaly, gamma, p.Cache)
                    .WithCancellationToken(ct)
                    .WithMo2Profile(p.Mo2Profile)
                    .WithMinimal(Minimal)
                    .WithPreserveUserLtx(PreserveUserSettings)
                    .WithPreserveMcmSettings(PreserveMcmSettings)
                    .WithUseStalkerGammaServerUrl(settings.StalkerGammaServerUrl)
                    .WithResumeState(resumeState)
                    .Build();
                try
                {
                    updateArgs.GroupedAddonRecords =
                        await installer.BuildUpdateGroupedAddonRecordsAsync(updateArgs);
                    // Update-specific: only re-extracts the git repo files that actually changed.
                    installer.BuildUpdateSpecialRepoRecords(updateArgs);
                    await installer.InstallAsync(updateArgs);
                }
                catch
                {
                    _resume.Write(resumeState, gamma);
                    throw;
                }
                _resume.Delete(gamma);
            }
        );
        if (result.Outcome == OperationOutcome.Succeeded)
        {
            SummaryText = "Updates applied";
            Updates.Clear();
        }
    }

    /// <summary>Mirror of the CLI's UpdateCmds.GetLocalGitRepoDiffs.</summary>
    private async Task<List<ModPackMakerRecordDiff>> GetLocalGitRepoDiffsAsync(
        GitService gitService,
        string gamma,
        System.Threading.CancellationToken cancellationToken
    )
    {
        var gammaDownloadsPath = Path.Join(gamma, "downloads");
        List<string> repos =
        [
            "gamma_setup",
            "gamma_large_files_v2",
            "Stalker_GAMMA",
            "teivaz_anomaly_gunslinger",
        ];
        const string repoOwner = "Grokitach";
        var localRepos = repos
            .Select(x => new { Name = x, Path = Path.Join(gammaDownloadsPath, $"{x}.git") })
            .Where(repoDir => Directory.Exists(repoDir.Path))
            .ToList();

        var diffs = new List<ModPackMakerRecordDiff>();
        foreach (var repoDir in localRepos)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var localSha = gitService.GetLatestCommitHash(repoDir.Path);
            var remoteSha =
                await _getRemoteGitRepoCommit.ExecuteAsync(repoOwner, repoDir.Name, cancellationToken)
                ?? "N/A";
            if (!string.Equals(localSha, remoteSha, StringComparison.OrdinalIgnoreCase))
            {
                diffs.Add(
                    new ModPackMakerRecordDiff(
                        DiffType.Modified,
                        new ModPackMakerRecord
                        {
                            DlLink = $"https://github.com/{repoOwner}/{repoDir.Name}",
                            AddonName = repoDir.Name,
                            Md5ModDb = localSha,
                            ZipName = localSha[..Math.Min(7, localSha.Length)],
                        },
                        new ModPackMakerRecord
                        {
                            DlLink = $"https://github.com/{repoOwner}/{repoDir.Name}",
                            AddonName = repoDir.Name,
                            Md5ModDb = remoteSha,
                            ZipName = remoteSha[..Math.Min(7, remoteSha.Length)],
                        }
                    )
                );
            }
        }
        return diffs;
    }

    private readonly OperationRunner _runner;
    private readonly ResumeService _resume;
    private bool _resumeIsUpdate;
    private readonly SettingsService _settings;
    private readonly GetRemoteGitRepoCommit _getRemoteGitRepoCommit;
    private readonly LogService _log;
}
