using System;
using System.IO;
using LibGit2Sharp;
using Stalker.Gamma.GammaInstallerServices.SpecialRepos;
using Stalker.Gamma.Services;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services;

/// <summary>What's installed for a profile, read from its folders.</summary>
/// <param name="GammaInstalled">ModOrganizer.exe is in the GAMMA folder.</param>
/// <param name="AnomalyInstalled">An Anomaly DX11 executable is in the Anomaly folder.</param>
/// <param name="GammaCommitShort">First 7 characters of the installed Stalker_GAMMA commit.</param>
/// <param name="HasResume">An install or update stopped part way and can be resumed.</param>
public sealed record InstallState(
    bool HasProfile,
    bool GammaInstalled,
    bool AnomalyInstalled,
    string? GammaCommitShort,
    DateTimeOffset? GammaCommitDate,
    bool HasResume
)
{
    public static readonly InstallState NoProfile = new(false, false, false, null, null, false);
}

/// <summary>
/// The active profile's <see cref="InstallState"/>, refreshed after every operation and when the
/// active profile changes. <see cref="Changed"/> fires on the thread that refreshed (the UI
/// thread for both of those).
/// </summary>
public sealed class InstallStateService
{
    public InstallStateService(
        SettingsService settings,
        OperationRunner runner,
        ResumeService resume,
        LogService log
    )
    {
        _settings = settings;
        _resume = resume;
        _log = log;
        Current = Get(settings.ActiveProfile);
        runner.Completed += (_, _) => Refresh();
        settings.ActiveProfileChanged += Refresh;
    }

    public InstallState Current { get; private set; }

    public event Action? Changed;

    public void Refresh()
    {
        Current = Get(_settings.ActiveProfile);
        Changed?.Invoke();
    }

    public InstallState Get(CliProfile? p)
    {
        if (p is null)
        {
            return InstallState.NoProfile;
        }
        var gammaInstalled = File.Exists(new GammaLayout(p.Gamma).Mo2Exe);
        var anomalyInstalled =
            File.Exists(Path.Join(p.Anomaly, "bin", "AnomalyDX11AVX.exe"))
            || File.Exists(Path.Join(p.Anomaly, "bin", "AnomalyDX11.exe"));
        var (commit, date) = ReadGammaCommit(p);
        return new InstallState(
            true,
            gammaInstalled,
            anomalyInstalled,
            commit is null ? null : commit[..Math.Min(7, commit.Length)],
            date,
            _resume.Find(p.Gamma) is not null
        );
    }

    private (string? Sha, DateTimeOffset? Date) ReadGammaCommit(CliProfile p)
    {
        var repoPath = Path.Join(new GammaLayout(p.Gamma).DownloadsDir, "Stalker_GAMMA.git");
        if (!Directory.Exists(repoPath))
        {
            return (null, null);
        }
        try
        {
            var sha = UpdateSpecialRepoRecord.GetInstalledCommit(repoPath, p.StalkerGammaRepoBranch);
            using var repo = new Repository(repoPath);
            return (sha, repo.Lookup<Commit>(sha)?.Committer.When);
        }
        catch (Exception e) when (e is GitUtilityException or LibGit2SharpException or IOException or UnauthorizedAccessException)
        {
            _log.AppendFileOnly($"Could not read the installed GAMMA version from {repoPath}: {e.Message}");
            return (null, null);
        }
    }

    private readonly SettingsService _settings;
    private readonly ResumeService _resume;
    private readonly LogService _log;
}
