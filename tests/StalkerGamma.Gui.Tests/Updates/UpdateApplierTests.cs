using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Updates;

namespace StalkerGamma.Gui.Tests.Updates;

public sealed class UpdateApplierTests : IDisposable
{
    private sealed class FakeBackups(Func<IProgress<double>?, Task<BackupInfo>> create) : IBackupService
    {
        public int Calls { get; private set; }

        public Task<BackupInfo> CreateAsync(CliProfile p, string reason, IProgress<double>? progress, CancellationToken ct)
        {
            Calls++;
            Assert.Equal(UpdateApplier.BackupReason, reason);
            return create(progress);
        }

        public Task<IReadOnlyList<BackupInfo>> ListAsync(CliProfile p, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<BackupInfo>>([]);

        public Task RestoreAsync(CliProfile p, BackupInfo b, CancellationToken ct) => Task.CompletedTask;

        public string GetBackupFolder(CliProfile p) => "/backups";
    }

    private sealed class RecordingProgress : IUpdateApplyProgress
    {
        public List<string> Events { get; } = [];

        public void Stage(string stage) => Events.Add($"stage {stage}");

        public void BackupProgress(double fraction) => Events.Add($"backup {fraction}");

        public void BackupFinished(BackupInfo? backup) => Events.Add(backup is null ? "backup skipped" : "backup done");

        public void BackupFailed(string reason) => Events.Add($"backup failed {reason}");
    }

    private static readonly UpdateRunOptions Options = new(true, true, false, true, null);
    private static readonly BackupInfo Made = new("/backups/b.zip", DateTimeOffset.UnixEpoch, 1024, "Before update", null, 3);

    private static readonly IServiceProvider Services = new ServiceCollection().BuildServiceProvider();

    private readonly TempDir _dir = new();
    private readonly LogService _log;
    private readonly RecordingProgress _progress = new();
    private readonly CliProfile _profile = new();
    private readonly List<(UpdateRunOptions Options, bool Resume)> _applied = [];

    public UpdateApplierTests() => _log = new LogService(_dir.Join("gui.log"));

    public void Dispose() => _dir.Dispose();

    private UpdateApplier Applier(IBackupService backups) =>
        new(
            backups,
            (_, _, options, resume, _) =>
            {
                _applied.Add((options, resume));
                return Task.CompletedTask;
            },
            _log
        );

    private Task<UpdateApplyReport> Run(IBackupService backups, bool backupFirst, bool resume = false, bool gameRunning = false) =>
        Applier(backups).RunAsync(
            Services,
            _profile,
            Options,
            backupFirst,
            resume,
            () => gameRunning,
            _progress,
            CancellationToken.None
        );

    [Fact]
    public async Task BackupNotSupported_StillApplies_AndReportsTheBackupMissing()
    {
        var backups = new FakeBackups(_ => throw new NotSupportedException("Backups aren't available yet."));

        var report = await Run(backups, backupFirst: true);

        Assert.True(report.BackupUnavailable);
        Assert.Null(report.Backup);
        Assert.Equal([(Options, false)], _applied);
        Assert.Equal(["stage Backing up saves", "backup skipped", "stage Applying updates"], _progress.Events);
    }

    [Fact]
    public async Task BackupFirst_BacksUpThenApplies()
    {
        var backups = new FakeBackups(progress =>
        {
            progress!.Report(0.5);
            progress.Report(2);
            return Task.FromResult(Made);
        });

        var report = await Run(backups, backupFirst: true);

        Assert.Same(Made, report.Backup);
        Assert.False(report.BackupUnavailable);
        Assert.Single(_applied);
        Assert.Equal(
            ["stage Backing up saves", "backup 0.5", "backup 1", "backup done", "stage Applying updates"],
            _progress.Events
        );
    }

    [Fact]
    public async Task BackupFailing_StopsBeforeAnythingIsApplied()
    {
        var backups = new FakeBackups(_ => throw new IOException("No space left on device"));

        var e = await Assert.ThrowsAsync<UpdateBackupException>(() => Run(backups, backupFirst: true));

        Assert.IsType<IOException>(e.InnerException);
        Assert.Contains("No space left on device", e.Message);
        Assert.Empty(_applied);
        Assert.Equal(["stage Backing up saves", "backup failed No space left on device"], _progress.Events);
    }

    [Fact]
    public async Task WithoutBackup_OnlyApplies()
    {
        var backups = new FakeBackups(_ => Task.FromResult(Made));

        var report = await Run(backups, backupFirst: false, resume: true);

        Assert.Equal(0, backups.Calls);
        Assert.Null(report.Backup);
        Assert.False(report.BackupUnavailable);
        Assert.Equal([(Options, true)], _applied);
        Assert.Equal(["stage Resuming the update"], _progress.Events);
    }

    [Fact]
    public async Task GameRunning_RefusesBeforeBackingUp()
    {
        var backups = new FakeBackups(_ => Task.FromResult(Made));

        await Assert.ThrowsAsync<GameRunningException>(() => Run(backups, backupFirst: true, gameRunning: true));

        Assert.Equal(0, backups.Calls);
        Assert.Empty(_applied);
    }

    [Fact]
    public async Task CancelledBackup_IsNotDressedUpAsABackupFailure()
    {
        using var cts = new CancellationTokenSource();
        var backups = new FakeBackups(_ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            Applier(backups)
                .RunAsync(
                    Services,
                    _profile,
                    Options,
                    true,
                    false,
                    () => false,
                    _progress,
                    cts.Token
                )
        );
        Assert.Empty(_applied);
    }
}
