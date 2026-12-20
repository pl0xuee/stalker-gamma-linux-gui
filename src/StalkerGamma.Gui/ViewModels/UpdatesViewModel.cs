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
using Stalker.Gamma.GammaInstallerServices.SpecialRepos;
using Stalker.Gamma.Models;
using Stalker.Gamma.Services;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.ViewModels;

public sealed record UpdateRow(string Status, string AddonName, string OldVersion, string NewVersion);

public partial class UpdatesViewModel : ViewModelBase, IPageViewModel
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
        ResumeService resume,
        GammaOperations operations,
        UpdateStatusService updateStatus
    )
    {
        _resume = resume;
        _runner = runner;
        _settings = settings;
        _getRemoteGitRepoCommit = getRemoteGitRepoCommit;
        _log = log;
        _operations = operations;
        _updateStatus = updateStatus;
        runner.Completed += (_, _) => Dispatcher.UIThread.Post(RefreshResume);
    }

    public Task OnNavigatedToAsync(string? section)
    {
        RefreshResume();
        return Task.CompletedTask;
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
            _log.Append(Strings.NoActiveProfile);
            return;
        }
        if (_runner.IsBusy)
        {
            return;
        }
        Updates.Clear();
        SummaryText = "Checking…";
        _updateStatus.ReportGammaCheckStarted();
        var result = await _runner.RunAsync(
            "Update check",
            async (sp, ct) =>
            {
                var installer = sp.GetRequiredService<IGammaInstaller>();
                var updateArgs = GammaInstallerArgs
                    .Create(p.Anomaly, p.Gamma, p.Cache)
                    .WithCancellationToken(ct)
                    .WithMo2Profile(p.Mo2Profile)
                    .Build();
                var diffed = await installer.DiffAddonRecordsAsync(updateArgs);

                var localGitRepoDiffs = await GetLocalGitRepoDiffsAsync(p, ct);
                var diffs = diffed.Diffs.Concat(localGitRepoDiffs).ToList();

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
                    _updateStatus.ReportGammaChecked(diffs.Count);
                });
            },
            OperationKind.UpdateCheck
        );
        if (result.Outcome != OperationOutcome.Succeeded)
        {
            SummaryText = "Check failed — see log";
            _updateStatus.ReportGammaCheckFailed(
                result.Friendly is { } f ? $"{f.Title}. {f.Message}" : "The check was cancelled."
            );
        }
    }

    [RelayCommand]
    private Task ApplyAsync() => RunApplyAsync(resume: false);

    private async Task RunApplyAsync(bool resume)
    {
        var p = _settings.ActiveProfile;
        if (p is null)
        {
            _log.Append(Strings.NoActiveProfile);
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
        // A resumed run continues with the choices it started with.
        var options =
            (resume ? _resume.LoadRunOptions(p.Gamma)?.Update : null)
            ?? new UpdateRunOptions(
                PreserveUserSettings,
                PreserveMcmSettings,
                UseGitRepoMirror: false,
                AutoRetry: true,
                DownloadThreads: null,
                Minimal
            );
        var result = await _runner.RunAsync(
            resume ? "Resume update" : "Update apply",
            (sp, ct) => _operations.ApplyUpdatesAsync(sp, p, options, resume, ct),
            OperationKind.Update,
            options.DownloadThreads,
            useGitRepoMirror: options.UseGitRepoMirror
        );
        if (result.Outcome == OperationOutcome.Succeeded)
        {
            SummaryText = "Updates applied";
            Updates.Clear();
            _updateStatus.ReportUpdatesApplied();
        }
    }

    /// <summary>
    /// Mirror of the CLI's UpdateCmds.GetLocalGitRepoDiffs: compares the commit each repo was last
    /// installed at against its profile branch upstream.
    /// </summary>
    private async Task<List<ModPackMakerRecordDiff>> GetLocalGitRepoDiffsAsync(
        Models.CliProfile profile,
        System.Threading.CancellationToken cancellationToken
    )
    {
        var gammaDownloadsPath = Path.Join(profile.Gamma, "downloads");
        List<(string Name, string Url, string Branch)> repos =
        [
            ("gamma_setup", profile.GammaSetupRepoUrl, profile.GammaSetupRepoBranch),
            ("gamma_large_files_v2", profile.GammaLargeFilesRepoUrl, profile.GammaLargeFilesRepoBranch),
            ("Stalker_GAMMA", profile.StalkerGammaRepoUrl, profile.StalkerGammaRepoBranch),
            (
                "teivaz_anomaly_gunslinger",
                profile.TeivazAnomalyGunslingerRepoUrl,
                profile.TeivazAnomalyGunslingerRepoBranch
            ),
        ];
        var localRepos = repos
            .Select(x => new
            {
                x.Name,
                x.Branch,
                DlLink = x.Url.TrimEnd('/'),
                Path = Path.Join(gammaDownloadsPath, $"{x.Name}.git"),
            })
            .Where(repoDir => Directory.Exists(repoDir.Path))
            .ToList();
        var remoteShas = await Task.WhenAll(
            localRepos.Select(repoDir =>
                GetRemoteCommitAsync(repoDir.Name, repoDir.DlLink, repoDir.Branch, cancellationToken)
            )
        );
        List<ModPackMakerRecord> localRecs = [];
        List<ModPackMakerRecord> remoteRecs = [];
        foreach (var (repoDir, remoteSha) in localRepos.Zip(remoteShas))
        {
            // a repo that couldn't be checked isn't reported as an update
            if (remoteSha is null)
            {
                continue;
            }
            var installedSha = UpdateSpecialRepoRecord.GetInstalledCommit(repoDir.Path, repoDir.Branch);
            localRecs.Add(RepoRecord(repoDir.Name, repoDir.DlLink, installedSha));
            remoteRecs.Add(RepoRecord(repoDir.Name, repoDir.DlLink, remoteSha));
        }
        return localRecs.Diff(remoteRecs);
    }

    private static ModPackMakerRecord RepoRecord(string name, string url, string sha) =>
        new()
        {
            DlLink = url,
            AddonName = name,
            Md5ModDb = sha,
            ZipName = sha.Length > 7 ? sha[..7] : sha,
        };

    /// <summary>
    /// The commit the repo's branch is at upstream, from GitHub's API for GitHub repos, or else
    /// like <c>git ls-remote</c>. Null, with a log line, if neither can tell.
    /// </summary>
    private async Task<string?> GetRemoteCommitAsync(
        string name,
        string url,
        string branch,
        System.Threading.CancellationToken cancellationToken
    )
    {
        List<string> errors = [];
        if (TryGetGithubOwnerAndRepo(url, out var owner, out var repo))
        {
            try
            {
                if (await _getRemoteGitRepoCommit.ExecuteAsync(owner, repo, branch, cancellationToken) is { } sha)
                {
                    return sha;
                }
            }
            // e.g. GitHub's rate limit for requests without a token
            catch (Exception e) when (!cancellationToken.IsCancellationRequested)
            {
                errors.Add(e.Message);
            }
        }

        try
        {
            if (await Task.Run(() => GitService.GetRemoteCommitSha(url, branch), cancellationToken) is { } sha)
            {
                return sha;
            }
            errors.Add($"it has no branch or tag named {branch}");
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            errors.Add(e.InnerException?.Message ?? e.Message);
        }

        _log.Append($"Unable to check {name} for updates from {url}: {string.Join("; ", errors)}");
        return null;
    }

    private static bool TryGetGithubOwnerAndRepo(string url, out string owner, out string repo)
    {
        owner = repo = "";
        if (
            !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        )
        {
            return false;
        }
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return false;
        }
        owner = segments[0];
        repo = segments[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase)
            ? segments[1][..^4]
            : segments[1];
        return true;
    }

    private readonly OperationRunner _runner;
    private readonly ResumeService _resume;
    private bool _resumeIsUpdate;
    private readonly SettingsService _settings;
    private readonly GetRemoteGitRepoCommit _getRemoteGitRepoCommit;
    private readonly LogService _log;
    private readonly GammaOperations _operations;
    private readonly UpdateStatusService _updateStatus;
}
