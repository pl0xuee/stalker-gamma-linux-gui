using Stalker.Gamma.GammaInstallerServices;
using StalkerGamma.Gui.Services;
using Event = Stalker.Gamma.GammaInstallerServices.GammaProgress.GammaInstallProgressEventArgs;

namespace StalkerGamma.Gui.Tests.Foundation;

public class ProgressTrackerTests
{
    private readonly ManualTime _time = new();
    private readonly ProgressTracker _tracker;

    public ProgressTrackerTests()
    {
        _tracker = new ProgressTracker(_time);
        _tracker.Begin(OperationKind.Install);
    }

    private static Event Ev(
        string name,
        double? progress,
        int complete,
        int total,
        GammaProgressType type = GammaProgressType.Download,
        long? bytes = null,
        long? totalBytes = null
    ) =>
        new()
        {
            Name = name,
            ProgressType = type,
            Progress = progress,
            BytesDownloaded = bytes,
            TotalBytes = totalBytes,
            Url = "",
            ArchiveName = "",
            DownloadPath = "",
            ExtractPath = "",
            Complete = complete,
            Total = total,
        };

    private ModProgressRow Row(string name) => _tracker.Rows.Single(r => r.Name == name);

    [Fact]
    public void Events_AddOneRowPerModInArrivalOrder()
    {
        _tracker.ApplyBatch([Ev("B", 0.1, 0, 4), Ev("A", 0.2, 0, 4), Ev("B", 0.5, 0, 4)]);

        Assert.Equal(["B", "A"], _tracker.Rows.Select(r => r.Name));
        Assert.Equal(0.5, Row("B").Progress);
        Assert.Equal("Download", Row("B").Phase);
        Assert.Equal(RowState.Active, Row("B").State);
        Assert.Equal("B", _tracker.CurrentItem);
        Assert.Equal(4, _tracker.Total);
        Assert.Equal(0, _tracker.OverallFraction);
    }

    [Fact]
    public void RepeatedLastEventWithAHigherCount_MarksTheModDone()
    {
        _tracker.ApplyBatch([Ev("A", 0.9, 0, 4, GammaProgressType.Extract)]);

        _tracker.ApplyBatch([Ev("A", 0.9, 1, 4, GammaProgressType.Extract)]);

        Assert.Equal(RowState.Done, Row("A").State);
        Assert.Equal(1, Row("A").Progress);
        Assert.Equal(1, _tracker.Completed);
        Assert.Equal(0.25, _tracker.OverallFraction);
    }

    [Fact]
    public void ProgressThatMoved_IsNotDone()
    {
        _tracker.ApplyBatch([Ev("A", 0.5, 0, 4), Ev("B", 0.1, 0, 4)]);

        // B's count went up because another mod finished, but B itself moved on.
        _tracker.ApplyBatch([Ev("B", 0.2, 1, 4)]);

        Assert.Equal(RowState.Active, Row("B").State);
    }

    [Fact]
    public void Skipped_IsDone()
    {
        _tracker.ApplyBatch([Ev("A", null, 0, 4, GammaProgressType.Skipped)]);

        Assert.Equal(RowState.Done, Row("A").State);
        Assert.False(Row("A").IsIndeterminate);
    }

    [Fact]
    public void UnknownSize_IsIndeterminateAndShowsBytes()
    {
        _tracker.ApplyBatch([Ev("A", null, 0, 4, bytes: 5 * 1024 * 1024)]);

        Assert.True(Row("A").IsIndeterminate);
        Assert.Equal("5.00 MB", Row("A").Detail);
    }

    [Fact]
    public void Bytes_AreSummedAndARestartedDownloadIsNotCountedTwice()
    {
        _tracker.ApplyBatch([Ev("A", 0.5, 0, 2, bytes: 500, totalBytes: 1000), Ev("B", 0.1, 0, 2, bytes: 100, totalBytes: 1000)]);
        Assert.Equal(600, _tracker.BytesDone);
        Assert.Equal(2000, _tracker.BytesTotal);

        _tracker.ApplyBatch([Ev("A", 0, 0, 2, bytes: 0, totalBytes: 1000)]);

        Assert.Equal(100, _tracker.BytesDone);
        Assert.Equal(2000, _tracker.BytesTotal);
    }

    [Fact]
    public void Speed_IsAveragedOverTheLastFiveSeconds()
    {
        _tracker.ApplyBatch([Ev("A", 0.1, 0, 1, bytes: 0, totalBytes: 100_000)]);
        _time.Advance(TimeSpan.FromSeconds(1));
        _tracker.ApplyBatch([Ev("A", 0.5, 0, 1, bytes: 50_000, totalBytes: 100_000)]);

        Assert.Equal(10_000, _tracker.BytesPerSecond);

        _time.Advance(TimeSpan.FromSeconds(6));
        _tracker.ApplyBatch([Ev("A", 0.5, 0, 1, bytes: 50_000, totalBytes: 100_000)]);

        Assert.Equal(0, _tracker.BytesPerSecond);
    }

    [Fact]
    public void Eta_ComesFromTheTimePerFinishedModOnceFiveAreDone()
    {
        for (var i = 1; i <= 4; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(10));
            _tracker.ApplyBatch([Ev($"M{i}", null, i, 10, GammaProgressType.Skipped)]);
        }
        Assert.Null(_tracker.Eta);

        _time.Advance(TimeSpan.FromSeconds(10));
        _tracker.ApplyBatch([Ev("M5", null, 5, 10, GammaProgressType.Skipped)]);

        Assert.Equal(TimeSpan.FromSeconds(50), _tracker.Eta);
    }

    [Fact]
    public void End_Succeeded_FinishesEveryRow()
    {
        _tracker.ApplyBatch([Ev("A", 0.5, 0, 2), Ev("B", null, 0, 2)]);

        _tracker.End(OperationOutcome.Succeeded);

        Assert.All(_tracker.Rows, r => Assert.Equal(RowState.Done, r.State));
        Assert.Equal(1, _tracker.OverallFraction);
        Assert.False(_tracker.IsActive);
    }

    [Fact]
    public void End_Failed_LeavesRowsWhereTheyStopped()
    {
        _tracker.ApplyBatch([Ev("A", 0.5, 0, 2)]);

        _tracker.End(OperationOutcome.Failed);

        Assert.Equal(RowState.Active, Row("A").State);
        Assert.Equal(0, _tracker.OverallFraction);
    }

    [Fact]
    public void AppSteps_ReportTheirOwnRowsAndOverallProgress()
    {
        _tracker.ReportRow("Create Proton prefix", "Running", null, "", RowState.Active);
        _tracker.ReportOverall(0.4, "Step 2 of 5");
        _tracker.ReportRow("Create Proton prefix", "Failed", null, "wine exited with 1", RowState.Failed);

        var row = Row("Create Proton prefix");
        Assert.Equal(RowState.Failed, row.State);
        Assert.Equal("wine exited with 1", row.Error);
        Assert.False(row.IsIndeterminate);
        Assert.Equal(0.4, _tracker.OverallFraction);
        Assert.Equal("Step 2 of 5", _tracker.OverallDetail);
    }

    [Fact]
    public void Begin_ClearsTheLastOperation()
    {
        _tracker.ApplyBatch([Ev("A", 0.5, 1, 2, bytes: 10, totalBytes: 20)]);
        _tracker.SetStage("Downloading mods");

        _tracker.Begin(OperationKind.Update);

        Assert.Empty(_tracker.Rows);
        Assert.Equal(0, _tracker.Completed);
        Assert.Equal(0, _tracker.BytesDone);
        Assert.Equal("", _tracker.Stage);
        Assert.Null(_tracker.OverallFraction);
        Assert.Equal(OperationKind.Update, _tracker.Kind);
        Assert.True(_tracker.IsActive);
    }
}
