using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Shell;
using StalkerGamma.Gui.ViewModels;
using StalkerGamma.Gui.Views;

namespace StalkerGamma.Gui.Tests.Shell;

public sealed class MainWindowCloseTests : IDisposable
{
    private readonly ShellHarness _shell = new();

    public void Dispose() => _shell.Dispose();

    private MainWindow OpenWindow()
    {
        var window = new MainWindow
        {
            DataContext = App.Services.GetRequiredService<MainViewModel>(),
            CloseGuard = new CloseGuard(_shell.Runner, _shell.Dialogs, _shell.Log),
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static async Task Settle(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task ClosingWhileBusy_IsCancelledAndAsks()
    {
        var window = OpenWindow();
        var run = _shell.StartEndlessRun(OperationKind.Install);

        window.Close();
        await Settle(() => _shell.Dialogs.Confirms.Count > 0);

        Assert.True(window.IsVisible);
        var confirm = Assert.Single(_shell.Dialogs.Confirms);
        Assert.Equal(CloseGuard.Title, confirm.Title);
        Assert.Equal(CloseGuard.ConfirmText, confirm.Confirm);
        Assert.True(_shell.Runner.IsBusy);

        _shell.Runner.Cancel();
        await run;
        window.Close();
        await Settle(() => !window.IsVisible);
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public async Task StopAndQuit_StopsTheRunThenCloses()
    {
        _shell.Dialogs.Answer = true;
        var window = OpenWindow();
        var run = _shell.StartEndlessRun(OperationKind.Update, "Update");

        window.Close();
        await Settle(() => !window.IsVisible);

        Assert.False(window.IsVisible);
        Assert.Equal(OperationOutcome.Cancelled, (await run).Outcome);
    }

    [AvaloniaFact]
    public async Task ClosingWhenIdle_DoesNotAskAndSavesTheLayout()
    {
        var settings = App.Services.GetRequiredService<GuiSettingsService>();
        var window = OpenWindow();
        window.Width = 1234;
        window.Height = 700;
        Dispatcher.UIThread.RunJobs();

        window.Close();
        await Settle(() => !window.IsVisible);

        Assert.False(window.IsVisible);
        Assert.Empty(_shell.Dialogs.Confirms);
        Assert.Equal(1234, settings.Current.Window.Width);
        Assert.Equal(700, settings.Current.Window.Height);
        Assert.False(settings.Current.Window.Maximized);
    }
}
