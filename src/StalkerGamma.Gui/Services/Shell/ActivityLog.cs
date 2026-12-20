using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace StalkerGamma.Gui.Services.Shell;

/// <summary>
/// The activity log pane: the recent lines of <see cref="LogService"/>, coloured, and whether the
/// pane is open. Pages that show a failure call <see cref="Show"/> from their "Show details"
/// button. Use on the UI thread.
/// </summary>
public sealed partial class ActivityLog : ObservableObject
{
    /// <summary>Older lines drop off the pane; the log file keeps everything.</summary>
    public const int MaxLines = 2000;

    public ActivityLog(LogService log, IDialogService dialogs, GuiSettingsService guiSettings)
    {
        _log = log;
        _dialogs = dialogs;
        _guiSettings = guiSettings;
        IsOpen = guiSettings.Current.LogPaneOpen;
        log.LineAdded += line => Dispatcher.UIThread.Post(() => Add(line));
    }

    public ObservableCollection<LogLine> Lines { get; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Tail new lines. Off lets you read back without a running install pulling you down.</summary>
    [ObservableProperty]
    public partial bool Follow { get; set; } = true;

    /// <summary>An error was logged since the pane was last open.</summary>
    [ObservableProperty]
    public partial bool HasUnseenErrors { get; private set; }

    [ObservableProperty]
    public partial string CountText { get; private set; } = Count(0);

    public bool CanOpenFile => _log.LogFilePath is not null;

    /// <summary>Raised with a short confirmation after Copy, for the status bar.</summary>
    public event Action<string>? Feedback;

    /// <summary>Opens the pane, e.g. from a page's "Show details".</summary>
    public void Show() => IsOpen = true;

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void Clear()
    {
        Lines.Clear();
        HasUnseenErrors = false;
        CountText = Count(0);
    }

    [RelayCommand]
    private async Task CopyAsync()
    {
        if (Lines.Count == 0)
        {
            return;
        }
        if (await _dialogs.CopyTextAsync(string.Join('\n', Lines.Select(l => l.ToString()))))
        {
            Feedback?.Invoke($"Copied {Count(Lines.Count)} to the clipboard");
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenFile))]
    private void OpenFile()
    {
        var (ok, message) = _dialogs.Reveal(_log.LogFilePath);
        if (!ok)
        {
            _log.Append($"Couldn't open the log folder: {message}");
        }
    }

    /// <summary>The latest write of the open state, for tests that delete the settings folder.</summary>
    internal Task LastSave { get; private set; } = Task.CompletedTask;

    internal void Add(string line)
    {
        var parsed = LogLineClassifier.Parse(line);
        Lines.Add(parsed);
        while (Lines.Count > MaxLines)
        {
            Lines.RemoveAt(0);
        }
        CountText = Count(Lines.Count);
        if (parsed.IsError && !IsOpen)
        {
            HasUnseenErrors = true;
        }
    }

    partial void OnIsOpenChanged(bool value)
    {
        if (value)
        {
            HasUnseenErrors = false;
        }
        if (_guiSettings.Current.LogPaneOpen != value)
        {
            _guiSettings.Current.LogPaneOpen = value;
            LastSave = SaveAsync();
        }
    }

    private async Task SaveAsync()
    {
        try
        {
            await _guiSettings.SaveAsync();
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            _log.AppendFileOnly($"Couldn't save the log pane state: {e.Message}");
        }
    }

    private static string Count(int lines) => lines == 1 ? "1 line" : $"{lines:N0} lines";

    private readonly LogService _log;
    private readonly IDialogService _dialogs;
    private readonly GuiSettingsService _guiSettings;
}
