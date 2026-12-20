using System;
using System.Threading.Tasks;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Services.Shell;

/// <summary>
/// Decides whether the window may close. Closing mid-run would kill 7-Zip and git halfway
/// through a write, or leave Steam shut down during Steam setup, so a running operation is
/// confirmed with the player, cancelled and given time to stop cleanly first.
/// </summary>
public sealed class CloseGuard(OperationRunner runner, IDialogService dialogs, LogService log)
{
    public const string Title = "An operation is running";
    public const string ConfirmText = "Stop and quit";

    /// <summary>How long a cancelled run gets to wind down before the app quits anyway.</summary>
    public TimeSpan StopTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// True when the window may close. Asks the shown page first (unsaved settings), then, when
    /// a run is in progress, whether to stop it; on yes it cancels the run and waits for it.
    /// Completes synchronously when there's nothing to ask.
    /// </summary>
    public async Task<bool> ConfirmCloseAsync(IPageViewModel? page)
    {
        if (page is not null && !await AskPageAsync(page))
        {
            return false;
        }
        if (!runner.IsBusy)
        {
            return true;
        }
        var name = runner.CurrentOperation;
        if (!await dialogs.ConfirmAsync(Title, ShellText.CloseMessage(runner.CurrentKind), ConfirmText, danger: true))
        {
            return false;
        }
        await StopAsync(name);
        return true;
    }

    /// <summary>Cancels whatever runs and waits up to <see cref="StopTimeout"/> for it to end.</summary>
    public async Task StopAsync(string? name)
    {
        if (!runner.IsBusy)
        {
            return;
        }
        log.Append($"Quitting: stopping {name ?? "the running operation"} first");
        runner.Cancel();
        var idle = runner.WhenIdle();
        if (await Task.WhenAny(idle, Task.Delay(StopTimeout)) != idle)
        {
            log.Append($"{name ?? "The operation"} didn't stop within {StopTimeout.TotalSeconds:0} seconds; quitting anyway");
        }
    }

    private async Task<bool> AskPageAsync(IPageViewModel page)
    {
        try
        {
            return await page.ConfirmLeaveAsync();
        }
        catch (Exception e)
        {
            // A page that can't answer must not trap the player in the app.
            log.Append($"Error while closing the page: {e.Message}");
            log.AppendFileOnly(e.ToString());
            return true;
        }
    }
}
