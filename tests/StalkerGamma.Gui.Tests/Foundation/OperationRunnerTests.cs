using Microsoft.Extensions.DependencyInjection;
using Stalker.Gamma.GammaInstallerServices;
using Stalker.Gamma.Models;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class OperationRunnerTests : IDisposable
{
    private sealed class FakeUtilities : IUtilitiesReady
    {
        public bool Ready { get; set; } = true;

        public (bool IsReady, string Reason) Check() => (Ready, Ready ? "" : "libcurl-impersonate is missing\nmore detail");
    }

    private readonly TempDir _dir = new();
    private readonly FakeUtilities _utilities = new();
    private readonly OperationRunner _runner;
    private readonly List<string> _events = [];

    public OperationRunnerTests()
    {
        var log = new LogService(_dir.Join("gui.log"));
        var gui = new GuiSettingsService(log, _dir.Join("gui-settings.json"));
        var settings = new SettingsService(new StalkerGammaSettings(), gui, log, _dir.Join("settings.json"), _ => null);
        var services = new ServiceCollection().BuildServiceProvider();
        _runner = new OperationRunner(services, settings, log, _utilities, new GammaProgress());
        _runner.Started += name => _events.Add($"started {name}");
        _runner.Completed += (name, result) => _events.Add($"completed {name} {result.Outcome}");
    }

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Run_Succeeds_AndRaisesStartedThenCompleted()
    {
        var ran = false;

        var result = await _runner.RunAsync("Work", (_, _) => Task.FromResult(ran = true), OperationKind.Maintenance);

        Assert.True(ran);
        Assert.Equal(OperationOutcome.Succeeded, result.Outcome);
        Assert.Equal(["started Work", "completed Work Succeeded"], _events);
        Assert.False(_runner.IsBusy);
    }

    [Fact]
    public async Task WithoutEngine_RunsEvenWhenAComponentIsMissing()
    {
        _utilities.Ready = false;

        var result = await _runner.RunAsync("Steam setup", (_, _) => Task.CompletedTask, usesEngine: false);

        Assert.Equal(OperationOutcome.Succeeded, result.Outcome);
    }

    [Fact]
    public async Task MissingComponent_FailsBeforeTheWorkStarts()
    {
        _utilities.Ready = false;
        var ran = false;

        var result = await _runner.RunAsync("Install", (_, _) => Task.FromResult(ran = true));

        Assert.False(ran);
        Assert.Equal(OperationOutcome.Failed, result.Outcome);
        Assert.IsType<MissingDependencyException>(result.Error);
        Assert.Equal(FailureKind.MissingDependency, result.Friendly?.Kind);
        Assert.Equal("libcurl-impersonate is missing", result.Friendly?.Message);
    }

    [Fact]
    public async Task SecondRun_WhileOneIsRunning_Fails()
    {
        var release = new TaskCompletionSource();
        var first = _runner.RunAsync("First", (_, _) => release.Task);

        var second = await _runner.RunAsync("Second", (_, _) => Task.CompletedTask);
        release.SetResult();

        Assert.Equal(OperationOutcome.Failed, second.Outcome);
        Assert.IsType<InvalidOperationException>(second.Error);
        Assert.Equal(OperationOutcome.Succeeded, (await first).Outcome);
    }

    [Fact]
    public async Task Cancel_IsCancelled_EvenWhenTheEngineWrapsIt()
    {
        var started = new TaskCompletionSource();
        var run = _runner.RunAsync(
            "Install",
            async (_, ct) =>
            {
                started.SetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException e)
                {
                    throw new InvalidOperationException("Error extracting repo", e);
                }
            }
        );
        await started.Task;

        _runner.Cancel();
        var result = await run;

        Assert.Equal(OperationOutcome.Cancelled, result.Outcome);
        Assert.Equal("completed Install Cancelled", _events[^1]);
    }

    [Fact]
    public async Task Failure_IsDescribedForThePlayer()
    {
        var result = await _runner.RunAsync("Install", (_, _) => throw new TimeoutException("slow server"));

        Assert.Equal(OperationOutcome.Failed, result.Outcome);
        Assert.Equal(FailureKind.Network, result.Friendly?.Kind);
    }

    [Fact]
    public async Task QuietRun_IsPreemptedByThePlayersRun()
    {
        var quietStarted = new TaskCompletionSource();
        var quiet = _runner.RunAsync(
            "Background check",
            async (_, ct) =>
            {
                quietStarted.SetResult();
                await Task.Delay(Timeout.Infinite, ct);
            },
            OperationKind.UpdateCheck,
            quiet: true
        );
        await quietStarted.Task;
        Assert.False(_runner.IsBusy);

        var loud = await _runner.RunAsync("Install", (_, _) => Task.CompletedTask);

        Assert.Equal(OperationOutcome.Cancelled, (await quiet).Outcome);
        Assert.Equal(OperationOutcome.Succeeded, loud.Outcome);
        Assert.Equal(["started Install", "completed Install Succeeded"], _events);
    }

    [Fact]
    public async Task QuietRun_WhileThePlayersRunIsGoing_Fails()
    {
        var release = new TaskCompletionSource();
        var loud = _runner.RunAsync("Install", (_, _) => release.Task);

        var quiet = await _runner.RunAsync("Background check", (_, _) => Task.CompletedTask, quiet: true);
        release.SetResult();
        await loud;

        Assert.Equal(OperationOutcome.Failed, quiet.Outcome);
    }

    [Fact]
    public async Task WhenIdle_WaitsForTheRunningOperation()
    {
        var release = new TaskCompletionSource();
        var run = _runner.RunAsync("Install", (_, _) => release.Task);

        var idle = _runner.WhenIdle();
        Assert.False(idle.IsCompleted);
        release.SetResult();
        await run;
        await idle;
    }
}
