using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Shell;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Tests.Shell;

public sealed class CloseGuardTests : IDisposable
{
    private sealed class Page(bool leave) : IPageViewModel
    {
        public int Asked { get; private set; }

        public Task OnNavigatedToAsync(string? section) => Task.CompletedTask;

        public Task<bool> ConfirmLeaveAsync()
        {
            Asked++;
            return leave ? Task.FromResult(true) : Task.FromResult(false);
        }
    }

    private sealed class BrokenPage : IPageViewModel
    {
        public Task OnNavigatedToAsync(string? section) => Task.CompletedTask;

        public Task<bool> ConfirmLeaveAsync() => throw new InvalidOperationException("boom");
    }

    private readonly ShellHarness _shell = new();
    private readonly CloseGuard _guard;

    public CloseGuardTests() => _guard = new CloseGuard(_shell.Runner, _shell.Dialogs, _shell.Log);

    public void Dispose() => _shell.Dispose();

    [Fact]
    public async Task Idle_ClosesWithoutAsking()
    {
        Assert.True(await _guard.ConfirmCloseAsync(null));
        Assert.Empty(_shell.Dialogs.Confirms);
    }

    [Fact]
    public async Task APageWithUnsavedChanges_CanKeepTheWindowOpen()
    {
        var page = new Page(leave: false);

        Assert.False(await _guard.ConfirmCloseAsync(page));
        Assert.Equal(1, page.Asked);
    }

    [Fact]
    public async Task APageThatThrows_DoesNotTrapThePlayer() =>
        Assert.True(await _guard.ConfirmCloseAsync(new BrokenPage()));

    [Fact]
    public async Task Busy_AsksAndKeepsRunningOnNo()
    {
        var run = _shell.StartEndlessRun(OperationKind.Install);

        Assert.False(await _guard.ConfirmCloseAsync(new Page(leave: true)));

        var (title, message, confirm, danger) = Assert.Single(_shell.Dialogs.Confirms);
        Assert.Equal("An operation is running", title);
        Assert.Equal(ShellText.CloseMessage(OperationKind.Install), message);
        Assert.Equal("Stop and quit", confirm);
        Assert.True(danger);
        Assert.True(_shell.Runner.IsBusy);

        _shell.Runner.Cancel();
        await run;
    }

    [Fact]
    public async Task Busy_StopsTheRunOnYes()
    {
        _shell.Dialogs.Answer = true;
        var run = _shell.StartEndlessRun(OperationKind.Update, "Update");

        Assert.True(await _guard.ConfirmCloseAsync(null));

        Assert.False(_shell.Runner.IsBusy);
        Assert.Equal(OperationOutcome.Cancelled, (await run).Outcome);
    }

    [Fact]
    public async Task Busy_GivesUpWaitingAfterTheTimeout()
    {
        _shell.Dialogs.Answer = true;
        var release = new TaskCompletionSource();
        var guard = new CloseGuard(_shell.Runner, _shell.Dialogs, _shell.Log) { StopTimeout = TimeSpan.FromMilliseconds(50) };
        var started = new TaskCompletionSource();
        var run = _shell.Runner.RunAsync(
            "Stubborn",
            (_, _) =>
            {
                started.SetResult();
                return release.Task;
            },
            OperationKind.Maintenance,
            usesEngine: false
        );
        await started.Task;

        Assert.True(await guard.ConfirmCloseAsync(null));

        Assert.True(_shell.Runner.IsBusy);
        release.SetResult();
        await run;
    }
}
