using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Stalker.Gamma.Factories;
using Stalker.Gamma.GammaInstallerServices;
using Stalker.Gamma.GammaInstallerServices.GammaInstaller;
using Stalker.Gamma.GammaInstallerServices.SpecialRepos;
using Stalker.Gamma.Models;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// The engine's install, update and Anomaly runs, as the CLI does them, plus what the GUI adds:
/// saving the run's options for Resume, and waiting out a dropped connection. Call these from
/// inside <see cref="OperationRunner.RunAsync"/> with the scope it passes in.
/// </summary>
public sealed class GammaOperations
{
    public static readonly IReadOnlyList<TimeSpan> DefaultRetryDelays =
    [
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(60),
        TimeSpan.FromSeconds(120),
    ];

    public GammaOperations(ResumeService resume, LogService log)
        : this(resume, log, DefaultRetryDelays) { }

    internal GammaOperations(ResumeService resume, LogService log, IReadOnlyList<TimeSpan> retryDelays)
    {
        _resume = resume;
        _log = log;
        _retryDelays = retryDelays;
    }

    /// <summary>Mirror of the CLI's full-install, resuming from resume.txt when asked.</summary>
    public Task FullInstallAsync(
        IServiceProvider sp,
        CliProfile p,
        InstallRunOptions o,
        bool resume,
        CancellationToken ct
    )
    {
        if (o.Offline && o.SkipExtractOnHashMatch)
        {
            // Same rule as the CLI: an offline install has no previous extraction to compare to.
            _log.Append("Skipping unchanged archives doesn't apply to an offline install, so every archive is extracted.");
            o = o with { SkipExtractOnHashMatch = false };
        }
        // Snapshot: resume.txt must land where this run started, whatever happens to the profile.
        var gamma = p.Gamma;
        SaveRunOptions(gamma, ResumeService.FullInstallCommand, resume, x => x with { Install = o, Update = null });
        var engine = sp.GetRequiredService<StalkerGammaSettings>();
        engine.UseAnomalyMirror = o.UseAnomalyMirror;
        engine.UseGitRepoMirror = o.UseGitRepoMirror;

        return WithRetries(
            sp,
            resume,
            o.AutoRetry,
            ct,
            attemptResume =>
                RunResumableAsync(
                    ResumeService.FullInstallCommand,
                    gamma,
                    attemptResume,
                    async state =>
                    {
                        IGammaInstaller installer = o.Offline
                            ? sp.GetRequiredService<OfflineGammaInstaller>()
                            : sp.GetRequiredService<IGammaInstaller>();
                        var args = GammaInstallerArgs
                            .Create(p.Anomaly, gamma, p.Cache)
                            .WithCancellationToken(ct)
                            .WithDownloadGithubArchives(!o.SkipGithubDownloads)
                            .WithSkipExtractOnHashMatch(o.SkipExtractOnHashMatch)
                            .WithMo2Profile(p.Mo2Profile)
                            .WithMinimal(o.Minimal)
                            .WithOffline(o.Offline)
                            .WithModPackMakerPath(NullIfBlank(o.ModPackMakerPath))
                            .WithModListPath(NullIfBlank(o.ModListPath))
                            .WithPreserveUserLtx(o.PreserveUserLtx)
                            .WithPreserveMcmSettings(o.PreserveMcm)
                            .WithUseStalkerGammaServerUrl(engine.StalkerGammaServerUrl)
                            .WithResumeState(state)
                            .Build();
                        args.GroupedAddonRecords = await installer.BuildGroupedAddonRecordsAsync(args);
                        args.AnomalyRecord = installer.BuildAnomalyRecord(args);
                        installer.BuildSpecialRepoRecords(args);
                        await installer.InstallAsync(args);
                    },
                    ct
                )
        );
    }

    /// <summary>Mirror of the CLI's update apply: only what changed since the last install.</summary>
    public Task ApplyUpdatesAsync(
        IServiceProvider sp,
        CliProfile p,
        UpdateRunOptions o,
        bool resume,
        CancellationToken ct
    )
    {
        var gamma = p.Gamma;
        SaveRunOptions(gamma, ResumeService.UpdateApplyCommand, resume, x => x with { Update = o, Install = null, OneClick = false });
        var engine = sp.GetRequiredService<StalkerGammaSettings>();
        engine.UseAnomalyMirror = false;
        engine.UseGitRepoMirror = o.UseGitRepoMirror;

        return WithRetries(
            sp,
            resume,
            o.AutoRetry,
            ct,
            attemptResume =>
                RunResumableAsync(
                    ResumeService.UpdateApplyCommand,
                    gamma,
                    attemptResume,
                    async state =>
                    {
                        var installer = sp.GetRequiredService<IGammaInstaller>();
                        var args = GammaInstallerArgs
                            .Create(p.Anomaly, gamma, p.Cache)
                            .WithCancellationToken(ct)
                            .WithMo2Profile(p.Mo2Profile)
                            .WithMinimal(o.Minimal)
                            .WithPreserveUserLtx(o.PreserveUserLtx)
                            .WithPreserveMcmSettings(o.PreserveMcm)
                            .WithSkipInstalledModOrganizer()
                            .WithUseStalkerGammaServerUrl(engine.StalkerGammaServerUrl)
                            .WithResumeState(state)
                            .Build();
                        args.GroupedAddonRecords = await installer.BuildUpdateGroupedAddonRecordsAsync(args);
                        // Only re-extracts the git repo files that actually changed.
                        installer.BuildUpdateSpecialRepoRecords(args);
                        await installer.InstallAsync(args);
                    },
                    ct
                )
        );
    }

    /// <summary>
    /// Mirror of the CLI's anomaly-install: download and extract Anomaly, then put back the files
    /// of GAMMA's that Anomaly's archive overwrites (e.g. its executables).
    /// </summary>
    public async Task InstallAnomalyAsync(
        IServiceProvider sp,
        CliProfile p,
        bool useMirror,
        CancellationToken ct
    )
    {
        sp.GetRequiredService<StalkerGammaSettings>().UseAnomalyMirror = useMirror;
        var factory = sp.GetRequiredService<IDownloadableRecordFactory>();
        var anomaly = factory.CreateAnomalyRecord(p.Cache, p.Anomaly);
        sp.GetRequiredService<GammaProgress>().TotalMods = 1;
        await anomaly.DownloadAsync(ct);
        await anomaly.ExtractAsync(ct);
        var restored = await StalkerGammaRepo.RestoreAnomalyPatchesAsync(
            p.Gamma,
            p.Anomaly,
            p.StalkerGammaRepoBranch,
            anomaly.ExtractedFiles,
            ct
        );
        if (restored is { Count: > 0 })
        {
            _log.Append(
                $"Put back {restored.Count} of GAMMA's files that Anomaly's archive replaced: {string.Join(", ", restored)}"
            );
        }
    }

    /// <summary>
    /// Runs <paramref name="attempt"/>, and after a failure <paramref name="isTransient"/> accepts,
    /// waits the next delay and runs it again with resume on. Cancelling during a wait throws
    /// OperationCanceledException.
    /// </summary>
    internal static async Task RetryTransientAsync(
        Func<bool, Task> attempt,
        bool firstResume,
        IReadOnlyList<TimeSpan> delays,
        Func<Exception, bool> isTransient,
        Action<string> log,
        CancellationToken ct
    )
    {
        var resume = firstResume;
        for (var i = 0; ; i++)
        {
            try
            {
                await attempt(resume);
                return;
            }
            catch (Exception e)
                when (i < delays.Count && !ct.IsCancellationRequested && isTransient(e))
            {
                var delay = delays[i];
                log($"Network problem: {e.Message}");
                log(
                    $"Trying again in {delay.TotalSeconds:0} seconds (attempt {i + 2} of {delays.Count + 1}). Finished downloads are kept. Press Cancel to stop."
                );
                await Task.Delay(delay, ct);
                resume = true;
            }
        }
    }

    private Task WithRetries(
        IServiceProvider sp,
        bool resume,
        bool autoRetry,
        CancellationToken ct,
        Func<bool, Task> attempt
    )
    {
        var first = true;
        return RetryTransientAsync(
            async attemptResume =>
            {
                if (!first)
                {
                    // Finished items count themselves again on the resumed pass.
                    sp.GetRequiredService<GammaProgress>().Reset();
                }
                first = false;
                await attempt(attemptResume);
            },
            resume,
            autoRetry ? _retryDelays : [],
            NetworkErrors.IsTransient,
            _log.Append,
            ct
        );
    }

    /// <summary>
    /// Loads resume.txt when resuming, runs <paramref name="body"/>, and on failure writes the
    /// progress back so the next run can continue instead of re-downloading 40 GB.
    /// </summary>
    private async Task RunResumableAsync(
        string command,
        string gamma,
        bool resume,
        Func<ResumeState, Task> body,
        CancellationToken ct
    )
    {
        var state = await _resume.LoadAsync(resume, gamma, command, ct);
        try
        {
            await body(state);
        }
        catch
        {
            _resume.Write(state, gamma);
            // Failed before any progress was saved: don't leave options behind that a later,
            // unrelated resume.txt (e.g. from the CLI) would pick up.
            _resume.DeleteRunOptionsIfOrphaned(gamma);
            throw;
        }
        _resume.Delete(gamma);
    }

    private void SaveRunOptions(
        string gamma,
        string command,
        bool resume,
        Func<ResumeRunOptions, ResumeRunOptions> update
    )
    {
        // OneClick belongs to the caller (it marks the run before starting); a resumed run keeps
        // the time the original run started.
        var existing = _resume.LoadRunOptions(gamma) ?? new ResumeRunOptions();
        var started = resume && existing.StartedUtc != default ? existing.StartedUtc : DateTimeOffset.UtcNow;
        _resume.WriteRunOptions(gamma, update(existing) with { Command = command, StartedUtc = started });
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private readonly ResumeService _resume;
    private readonly LogService _log;
    private readonly IReadOnlyList<TimeSpan> _retryDelays;
}
