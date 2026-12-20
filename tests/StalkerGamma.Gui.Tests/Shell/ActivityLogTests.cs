using StalkerGamma.Gui.Services.Shell;

namespace StalkerGamma.Gui.Tests.Shell;

public sealed class ActivityLogTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();
    private readonly ActivityLog _log;

    public ActivityLogTests() => _log = new ActivityLog(_shell.Log, _shell.Dialogs, _shell.GuiSettings);

    public async ValueTask DisposeAsync()
    {
        await _log.LastSave;
        _shell.Dispose();
    }

    [Fact]
    public void StartsClosed_LikeTheLastSession()
    {
        Assert.False(_log.IsOpen);
        Assert.True(_log.Follow);
        Assert.Equal("0 lines", _log.CountText);
    }

    [Fact]
    public void Lines_AreParsedAndCounted()
    {
        _log.Add("[10:00:00] Download failed");
        Assert.Equal("1 line", _log.CountText);

        _log.Add("[10:00:01] Install finished");

        Assert.Equal("2 lines", _log.CountText);
        Assert.Equal(LogLineKind.Error, _log.Lines[0].Kind);
        Assert.Equal(LogLineKind.Success, _log.Lines[1].Kind);
    }

    [Fact]
    public void Lines_AreCapped_OldestFirst()
    {
        for (var i = 0; i < ActivityLog.MaxLines + 5; i++)
        {
            _log.Add($"[10:00:00] line {i}");
        }

        Assert.Equal(ActivityLog.MaxLines, _log.Lines.Count);
        Assert.Equal("line 5", _log.Lines[0].Message);
        Assert.Equal("2,000 lines", _log.CountText);
    }

    [Fact]
    public void AnErrorWhileClosed_IsFlaggedUntilTheLogOpens()
    {
        _log.Add("[10:00:00] Downloading");
        Assert.False(_log.HasUnseenErrors);

        _log.Add("[10:00:01] Download failed");
        Assert.True(_log.HasUnseenErrors);

        _log.Show();

        Assert.True(_log.IsOpen);
        Assert.False(_log.HasUnseenErrors);
    }

    [Fact]
    public void AnErrorWhileOpen_IsAlreadySeen()
    {
        _log.Show();

        _log.Add("[10:00:01] Download failed");

        Assert.False(_log.HasUnseenErrors);
    }

    [Fact]
    public void Clear_EmptiesThePaneAndTheFlag()
    {
        _log.Add("[10:00:01] Download failed");

        _log.ClearCommand.Execute(null);

        Assert.Empty(_log.Lines);
        Assert.False(_log.HasUnseenErrors);
        Assert.Equal("0 lines", _log.CountText);
    }

    [Fact]
    public void OpenState_IsRemembered()
    {
        _log.ToggleCommand.Execute(null);
        Assert.True(_shell.GuiSettings.Current.LogPaneOpen);

        _log.CloseCommand.Execute(null);
        Assert.False(_shell.GuiSettings.Current.LogPaneOpen);
    }

    [Fact]
    public async Task Copy_CopiesEveryLineWithItsTime()
    {
        string? feedback = null;
        _log.Feedback += message => feedback = message;
        _log.Add("[10:00:00] one");
        _log.Add("[10:00:01] two");

        await _log.CopyCommand.ExecuteAsync(null);

        Assert.Equal(["[10:00:00] one\n[10:00:01] two"], _shell.Dialogs.Copied);
        Assert.Equal("Copied 2 lines to the clipboard", feedback);
    }

    [Fact]
    public async Task Copy_DoesNothingWhenEmpty()
    {
        await _log.CopyCommand.ExecuteAsync(null);

        Assert.Empty(_shell.Dialogs.Copied);
    }

    [Fact]
    public void OpenFile_RevealsTheLogFile()
    {
        _log.OpenFileCommand.Execute(null);

        Assert.Equal([_shell.Log.LogFilePath], _shell.Dialogs.Revealed);
    }
}
