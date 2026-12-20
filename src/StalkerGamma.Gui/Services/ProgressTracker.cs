using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Stalker.Gamma.GammaInstallerServices;

namespace StalkerGamma.Gui.Services;

/// <summary>State of one row in the per-mod progress table.</summary>
public enum RowState
{
    Queued,
    Active,
    Done,
    Failed,
}

/// <summary>One mod (or step) in the progress table; read by ModProgressGrid by property name.</summary>
public partial class ModProgressRow : ObservableObject
{
    public required string Name { get; init; }

    [ObservableProperty]
    public partial string Phase { get; set; } = "";

    [ObservableProperty]
    public partial double Progress { get; set; }

    /// <summary>True while a download reports no total size (shows a busy bar, not a bogus percentage).</summary>
    [ObservableProperty]
    public partial bool IsIndeterminate { get; set; }

    /// <summary>"47.30 %" or, when the size is unknown, "123.45 MB".</summary>
    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    [ObservableProperty]
    public partial RowState State { get; set; } = RowState.Active;

    [ObservableProperty]
    public partial string Error { get; set; } = "";
}

/// <summary>
/// The one place progress of the running operation is collected: per-mod rows, overall counts,
/// download speed and an estimate of the time left. Fed by the engine's GammaProgress for engine
/// operations and by <see cref="ReportRow"/>/<see cref="ReportOverall"/> for the app's own steps.
/// All members are read and changed on the UI thread.
/// </summary>
public sealed partial class ProgressTracker : ObservableObject
{
    private static readonly TimeSpan SpeedWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MinByteHistoryForEta = TimeSpan.FromSeconds(20);
    private const int MinCompletionsForEta = 5;

    public ProgressTracker(GammaProgress gammaProgress, OperationRunner runner)
        : this(TimeProvider.System)
    {
        // Batch (not sample) so no per-mod terminal state is lost, then apply on the UI thread.
        Observable
            .FromEventPattern<GammaProgress.GammaInstallProgressEventArgs>(
                h => gammaProgress.ProgressChanged += h,
                h => gammaProgress.ProgressChanged -= h
            )
            .Select(x => x.EventArgs)
            .Buffer(TimeSpan.FromMilliseconds(250))
            .Where(batch => batch.Count > 0)
            .Subscribe(batch => Dispatcher.UIThread.Post(() => ApplyBatch(batch)));
        runner.Started += _ => Begin(runner.CurrentKind ?? OperationKind.Other);
        runner.Completed += (_, result) => End(result.Outcome);
    }

    internal ProgressTracker(TimeProvider time)
    {
        _time = time;
    }

    public ObservableCollection<ModProgressRow> Rows { get; } = [];

    /// <summary>0..1 across the whole operation, or null when it can't be known yet.</summary>
    [ObservableProperty]
    public partial double? OverallFraction { get; private set; }

    /// <summary>Short text next to the overall bar for steps that report their own progress.</summary>
    [ObservableProperty]
    public partial string? OverallDetail { get; private set; }

    [ObservableProperty]
    public partial int Completed { get; private set; }

    [ObservableProperty]
    public partial int Total { get; private set; }

    [ObservableProperty]
    public partial long BytesDone { get; private set; }

    /// <summary>Sum of the sizes of downloads whose size is known.</summary>
    [ObservableProperty]
    public partial long BytesTotal { get; private set; }

    [ObservableProperty]
    public partial double BytesPerSecond { get; private set; }

    /// <summary>Time left, once there's enough history to guess; null before that.</summary>
    [ObservableProperty]
    public partial TimeSpan? Eta { get; private set; }

    /// <summary>What the operation is doing, e.g. "Downloading mods".</summary>
    [ObservableProperty]
    public partial string Stage { get; private set; } = "";

    /// <summary>The mod or step that reported most recently.</summary>
    [ObservableProperty]
    public partial string CurrentItem { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsActive { get; private set; }

    [ObservableProperty]
    public partial OperationKind? Kind { get; private set; }

    /// <summary>Clears everything for a new operation.</summary>
    public void Begin(OperationKind kind)
    {
        Rows.Clear();
        _rows.Clear();
        _lastEvent.Clear();
        _lastBytes.Clear();
        _byteSamples.Clear();
        _firstByteSample = null;
        _startedAt = _time.GetUtcNow();
        _overallOverride = false;
        OverallFraction = null;
        OverallDetail = null;
        Completed = 0;
        Total = 0;
        BytesDone = 0;
        BytesTotal = 0;
        BytesPerSecond = 0;
        Eta = null;
        Stage = "";
        CurrentItem = "";
        Kind = kind;
        IsActive = true;
    }

    /// <summary>Marks the end of the operation; on success every row still running is done.</summary>
    public void End(OperationOutcome outcome)
    {
        IsActive = false;
        Eta = null;
        BytesPerSecond = 0;
        if (outcome != OperationOutcome.Succeeded)
        {
            return;
        }
        foreach (var row in Rows.Where(r => r.State is RowState.Active or RowState.Queued))
        {
            MarkDone(row);
        }
        if (Total > 0 || _overallOverride)
        {
            OverallFraction = 1;
        }
    }

    public void SetStage(string stage) => Stage = stage;

    /// <summary>Adds or updates a row for a step the app runs itself (not the engine).</summary>
    public void ReportRow(string name, string phase, double? fraction, string detail, RowState state)
    {
        var row = GetOrAddRow(name);
        row.Phase = phase;
        row.IsIndeterminate = fraction is null && state == RowState.Active;
        row.Progress = state == RowState.Done ? 1 : fraction ?? 0;
        row.Detail = detail;
        row.State = state;
        row.Error = state == RowState.Failed ? detail : "";
        CurrentItem = name;
    }

    /// <summary>Overall progress for operations the engine doesn't report on.</summary>
    public void ReportOverall(double? fraction, string? detail)
    {
        _overallOverride = true;
        OverallFraction = fraction is { } f ? Math.Clamp(f, 0, 1) : null;
        OverallDetail = detail;
    }

    internal void ApplyBatch(IList<GammaProgress.GammaInstallProgressEventArgs> batch)
    {
        var now = _time.GetUtcNow();
        foreach (var e in batch)
        {
            if (string.IsNullOrEmpty(e.Name))
            {
                continue;
            }
            var isNew = !_rows.ContainsKey(e.Name);
            var row = GetOrAddRow(e.Name);
            // The engine raises a mod's last event again, with the completed count raised, when
            // it finishes that mod: that repeat is the only "this one is done" signal it gives.
            var finished =
                !isNew
                && e.Complete > Completed
                && _lastEvent.TryGetValue(e.Name, out var previous)
                && previous.Type == e.ProgressType
                && previous.Progress == e.Progress
                && previous.Bytes == e.BytesDownloaded;
            _lastEvent[e.Name] = (e.ProgressType, e.Progress, e.BytesDownloaded);

            row.Phase = e.ProgressType.GetHumanReadableString();
            row.IsIndeterminate = e.Progress is null;
            row.Progress = e.Progress ?? 0;
            row.Detail = e.GetHumanReadableProgress();
            if (finished || e.ProgressType == GammaProgressType.Skipped)
            {
                MarkDone(row);
            }
            else if (row.State != RowState.Done)
            {
                row.State = RowState.Active;
            }
            CurrentItem = e.Name;

            if (e.Complete > Completed)
            {
                Completed = e.Complete;
            }
            if (e.Total > 0)
            {
                Total = e.Total;
            }
            TrackBytes(e, now);
        }
        if (!_overallOverride && Total > 0)
        {
            OverallFraction = Math.Clamp((double)Completed / Total, 0, 1);
        }
        UpdateSpeedAndEta(now);
    }

    private void TrackBytes(GammaProgress.GammaInstallProgressEventArgs e, DateTimeOffset now)
    {
        if (e.BytesDownloaded is not { } bytes)
        {
            return;
        }
        var last = _lastBytes.TryGetValue(e.Name, out var l) ? l : (Bytes: 0L, Total: (long?)null);
        var delta = bytes - last.Bytes;
        // A restarted download goes back to 0; only count bytes that were actually added.
        if (delta > 0)
        {
            _byteSamples.Enqueue((now, delta));
            _firstByteSample ??= now;
        }
        BytesDone += bytes - last.Bytes;
        if (e.TotalBytes is { } total && last.Total != total)
        {
            BytesTotal += total - (last.Total ?? 0);
        }
        _lastBytes[e.Name] = (bytes, e.TotalBytes ?? last.Total);
    }

    private void UpdateSpeedAndEta(DateTimeOffset now)
    {
        while (_byteSamples.TryPeek(out var oldest) && now - oldest.At > SpeedWindow)
        {
            _byteSamples.Dequeue();
        }
        var windowBytes = _byteSamples.Sum(s => s.Bytes);
        BytesPerSecond = windowBytes / SpeedWindow.TotalSeconds;

        if (Completed >= MinCompletionsForEta && Total > Completed)
        {
            var perItem = (now - _startedAt) / Completed;
            Eta = perItem * (Total - Completed);
        }
        else if (
            _firstByteSample is { } first
            && now - first >= MinByteHistoryForEta
            && BytesPerSecond > 0
            && BytesTotal > BytesDone
        )
        {
            Eta = TimeSpan.FromSeconds((BytesTotal - BytesDone) / BytesPerSecond);
        }
        else
        {
            Eta = null;
        }
    }

    private ModProgressRow GetOrAddRow(string name)
    {
        if (!_rows.TryGetValue(name, out var row))
        {
            row = new ModProgressRow { Name = name };
            _rows[name] = row;
            Rows.Add(row);
        }
        return row;
    }

    private static void MarkDone(ModProgressRow row)
    {
        row.State = RowState.Done;
        row.IsIndeterminate = false;
        row.Progress = 1;
    }

    private readonly TimeProvider _time;
    private readonly Dictionary<string, ModProgressRow> _rows = [];
    private readonly Dictionary<string, (GammaProgressType Type, double? Progress, long? Bytes)> _lastEvent = [];
    private readonly Dictionary<string, (long Bytes, long? Total)> _lastBytes = [];
    private readonly Queue<(DateTimeOffset At, long Bytes)> _byteSamples = new();
    private DateTimeOffset? _firstByteSample;
    private DateTimeOffset _startedAt;
    private bool _overallOverride;
}
