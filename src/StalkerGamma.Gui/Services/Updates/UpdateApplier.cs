using System;
using System.Threading;
using System.Threading.Tasks;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Services.Updates;

/// <summary>Where an update run reports its steps; called from the run's thread.</summary>
public interface IUpdateApplyProgress
{
    void Stage(string stage);

    /// <summary>The saves backup's own progress, 0..1.</summary>
    void BackupProgress(double fraction);

    /// <summary>The backup ended: <paramref name="backup"/> is null when this build can't make one.</summary>
    void BackupFinished(BackupInfo? backup);

    /// <summary>The backup failed, so the update won't start.</summary>
    void BackupFailed(string reason);
}

/// <summary>What happened around the update itself.</summary>
/// <param name="Backup">The backup made first, if one was asked for and made.</param>
/// <param name="BackupUnavailable">A backup was asked for but this build can't make one.</param>
public sealed record UpdateApplyReport(BackupInfo? Backup, bool BackupUnavailable);

/// <summary>The saves backup failed, so the update didn't start.</summary>
public sealed class UpdateBackupException(Exception inner)
    : Exception($"Couldn't back up your saves: {inner.Message}", inner);

/// <summary>
/// One update run, as the Updates page starts it inside <see cref="OperationRunner.RunAsync"/>:
/// refuse while the game is open, back up saves when asked, then apply.
/// </summary>
public sealed class UpdateApplier
{
    public const string BackupReason = "Before update";

    public UpdateApplier(IBackupService backups, GammaOperations operations, LogService log)
        : this(backups, operations.ApplyUpdatesAsync, log) { }

    internal UpdateApplier(
        IBackupService backups,
        Func<IServiceProvider, CliProfile, UpdateRunOptions, bool, CancellationToken, Task> apply,
        LogService log
    )
    {
        _backups = backups;
        _apply = apply;
        _log = log;
    }

    public async Task<UpdateApplyReport> RunAsync(
        IServiceProvider sp,
        CliProfile p,
        UpdateRunOptions options,
        bool backupFirst,
        bool resume,
        Func<bool> isGameRunning,
        IUpdateApplyProgress progress,
        CancellationToken ct
    )
    {
        // Checked again here: the button state can be a few seconds behind the process list.
        if (isGameRunning())
        {
            throw new GameRunningException("Close S.T.A.L.K.E.R. Anomaly and Mod Organizer before updating.");
        }

        BackupInfo? backup = null;
        var unavailable = false;
        if (backupFirst)
        {
            progress.Stage("Backing up saves");
            try
            {
                backup = await _backups.CreateAsync(p, BackupReason, new Progress(progress), ct);
            }
            catch (NotSupportedException e)
            {
                unavailable = true;
                _log.Append($"Saves weren't backed up: {e.Message}");
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                progress.BackupFailed(e.Message);
                throw new UpdateBackupException(e);
            }
            if (backup is not null)
            {
                _log.Append($"Saves backed up to {backup.Path}");
            }
            progress.BackupFinished(backup);
        }

        progress.Stage(resume ? "Resuming the update" : "Applying updates");
        await _apply(sp, p, options, resume, ct);
        return new UpdateApplyReport(backup, unavailable);
    }

    // Synchronous on purpose: Progress<T> would post to whatever context created it.
    private sealed class Progress(IUpdateApplyProgress sink) : IProgress<double>
    {
        public void Report(double value) => sink.BackupProgress(Math.Clamp(value, 0, 1));
    }

    private readonly IBackupService _backups;
    private readonly Func<IServiceProvider, CliProfile, UpdateRunOptions, bool, CancellationToken, Task> _apply;
    private readonly LogService _log;
}
