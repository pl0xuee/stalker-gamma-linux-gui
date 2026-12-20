using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Stalker.Gamma.GammaInstallerServices.GammaInstaller;
using Stalker.Gamma.GammaInstallerServices.SpecialRepos;
using Stalker.Gamma.Services;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services.Updates;

/// <summary>Where one of GAMMA's git repositories is installed and where its branch is now.</summary>
/// <param name="InstalledSha">Null when the installed commit couldn't be read.</param>
/// <param name="RemoteSha">Null when neither GitHub nor the git server could be reached.</param>
public sealed record RepoRevision(string Name, string Url, string Branch, string? InstalledSha, string? RemoteSha)
{
    public bool WasChecked => InstalledSha is not null && RemoteSha is not null;

    public bool HasUpdate =>
        WasChecked && !string.Equals(InstalledSha, RemoteSha, StringComparison.OrdinalIgnoreCase);
}

/// <summary>What a check found.</summary>
/// <param name="Changelogs">Commit lists for the repos shown under What's new, newest first.</param>
public sealed record UpdateCheckResult(
    IReadOnlyList<UpdateRow> Rows,
    IReadOnlyList<RepoRevision> Repos,
    IReadOnlyList<RepoChangelog> Changelogs
)
{
    public static readonly UpdateCheckResult Empty = new([], [], []);

    /// <summary>Repos that couldn't be compared, so their updates are unknown.</summary>
    public IReadOnlyList<string> UncheckedRepos => [.. Repos.Where(r => !r.WasChecked).Select(r => r.Name)];
}

/// <summary>
/// Mirror of the CLI's update check: compares the installed mod list with the latest one, and
/// each git repo's installed commit with its branch upstream. Call inside
/// <see cref="OperationRunner.RunAsync"/> with the scope it passes in.
/// </summary>
public sealed class UpdateCheckService(
    GetRemoteGitRepoCommit getRemoteGitRepoCommit,
    GammaChangelogService changelog,
    LogService log
)
{
    /// <summary>Repos whose commits are listed under What's new; the others only get a count.</summary>
    public static readonly IReadOnlySet<string> WhatsNewRepos = new HashSet<string>(StringComparer.Ordinal)
    {
        "Stalker_GAMMA",
        "gamma_setup",
    };

    public async Task<UpdateCheckResult> CheckAsync(IServiceProvider sp, CliProfile p, CancellationToken ct)
    {
        var installer = sp.GetRequiredService<IGammaInstaller>();
        var args = GammaInstallerArgs
            .Create(p.Anomaly, p.Gamma, p.Cache)
            .WithCancellationToken(ct)
            .WithMo2Profile(p.Mo2Profile)
            .Build();
        var addons = installer.DiffAddonRecordsAsync(args);
        var repos = GetRepoRevisionsAsync(p, ct);
        await Task.WhenAll(addons, repos);

        var changelogs = await GetChangelogsAsync(repos.Result, ct);
        var rows = UpdateRows.Build(
            addons.Result.Diffs,
            repos.Result,
            changelogs.ToDictionary(c => c.Repo, c => c.TotalCommits)
        );
        return new UpdateCheckResult(
            rows,
            repos.Result,
            [.. changelogs.Where(c => WhatsNewRepos.Contains(c.Repo) && c.Commits.Count > 0)]
        );
    }

    /// <summary>The four repos, as in the CLI's UpdateCmds.GetLocalGitRepoDiffs; ones not on disk are left out.</summary>
    internal static IReadOnlyList<(string Name, string Url, string Branch)> Repos(CliProfile p) =>
        [
            ("Stalker_GAMMA", p.StalkerGammaRepoUrl, p.StalkerGammaRepoBranch),
            ("gamma_setup", p.GammaSetupRepoUrl, p.GammaSetupRepoBranch),
            ("gamma_large_files_v2", p.GammaLargeFilesRepoUrl, p.GammaLargeFilesRepoBranch),
            ("teivaz_anomaly_gunslinger", p.TeivazAnomalyGunslingerRepoUrl, p.TeivazAnomalyGunslingerRepoBranch),
        ];

    private async Task<IReadOnlyList<RepoRevision>> GetRepoRevisionsAsync(CliProfile p, CancellationToken ct)
    {
        var downloads = new GammaLayout(p.Gamma).DownloadsDir;
        var local = Repos(p)
            .Select(r => (r.Name, Url: r.Url.TrimEnd('/'), r.Branch, Path: Path.Join(downloads, $"{r.Name}.git")))
            .Where(r => Directory.Exists(r.Path))
            .ToList();
        var remote = await Task.WhenAll(local.Select(r => GetRemoteCommitAsync(r.Name, r.Url, r.Branch, ct)));
        return [.. local.Zip(remote, (r, sha) => new RepoRevision(r.Name, r.Url, r.Branch, GetInstalledCommit(r.Name, r.Path, r.Branch), sha))];
    }

    private string? GetInstalledCommit(string name, string path, string branch)
    {
        try
        {
            return UpdateSpecialRepoRecord.GetInstalledCommit(path, branch);
        }
        catch (Exception e)
        {
            log.AppendFileOnly($"Couldn't read which version of {name} is installed: {e.Message}");
            return null;
        }
    }

    private async Task<IReadOnlyList<RepoChangelog>> GetChangelogsAsync(
        IReadOnlyList<RepoRevision> repos,
        CancellationToken ct
    )
    {
        var lookups = repos
            .Where(r => r.HasUpdate)
            .Select(r =>
                TryGetGithubOwnerAndRepo(r.Url, out var owner, out var repo)
                    ? changelog.GetAsync(owner, repo, r.InstalledSha!, r.RemoteSha!, ct)
                    : Task.FromResult<RepoChangelog?>(null)
            );
        var found = await Task.WhenAll(lookups);
        // Name the changelog after the local repo folder, which is what the table shows.
        return
        [
            .. repos
                .Where(r => r.HasUpdate)
                .Zip(found, (r, c) => c is null ? null : c with { Repo = r.Name })
                .OfType<RepoChangelog>(),
        ];
    }

    /// <summary>
    /// The commit the repo's branch is at upstream, from GitHub's API for GitHub repos, or else
    /// like <c>git ls-remote</c>. Null, with a log line, if neither can tell.
    /// </summary>
    private async Task<string?> GetRemoteCommitAsync(string name, string url, string branch, CancellationToken ct)
    {
        List<string> errors = [];
        if (TryGetGithubOwnerAndRepo(url, out var owner, out var repo))
        {
            try
            {
                if (await getRemoteGitRepoCommit.ExecuteAsync(owner, repo, branch, ct) is { } sha)
                {
                    return sha;
                }
            }
            // e.g. GitHub's rate limit for requests without a token
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                errors.Add(e.Message);
            }
        }

        try
        {
            if (await Task.Run(() => GitService.GetRemoteCommitSha(url, branch), ct) is { } sha)
            {
                return sha;
            }
            errors.Add($"it has no branch or tag named {branch}");
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            errors.Add(e.InnerException?.Message ?? e.Message);
        }

        log.AppendFileOnly($"Couldn't check {name} for updates from {url}: {string.Join("; ", errors)}");
        return null;
    }

    /// <summary>Owner and repository name of a github.com URL, with or without ".git" and a trailing slash.</summary>
    internal static bool TryGetGithubOwnerAndRepo(string url, out string owner, out string repo)
    {
        owner = repo = "";
        if (
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("https" or "http")
            || !(
                uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase)
            )
        )
        {
            return false;
        }
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return false;
        }
        var name = segments[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? segments[1][..^4] : segments[1];
        if (name.Length == 0)
        {
            return false;
        }
        owner = segments[0];
        repo = name;
        return true;
    }
}
