using System.Diagnostics;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Shell;

namespace StalkerGamma.Gui.Tests.Shell;

public sealed class NotificationServiceTests : IDisposable
{
    private readonly ShellHarness _shell = new();
    private readonly ManualTime _time = new();
    private readonly List<ProcessStartInfo> _launched = [];
    private string? _notifySend = "/usr/bin/notify-send";

    public void Dispose() => _shell.Dispose();

    private NotificationService Create() =>
        new(_shell.Runner, _shell.GuiSettings, _shell.Log, _time, _ => _notifySend, _launched.Add);

    private async Task RunFor(TimeSpan duration, OperationKind kind, bool fail = false)
    {
        await _shell.Runner.RunAsync(
            "Install",
            (_, _) =>
            {
                _time.Advance(duration);
                return fail ? throw new IOException("No space left on device") : Task.CompletedTask;
            },
            kind,
            usesEngine: false
        );
    }

    [Theory]
    [InlineData(OperationKind.Install, 61, false, true, true)]
    [InlineData(OperationKind.Update, 61, false, true, true)]
    [InlineData(OperationKind.AnomalyInstall, 61, false, true, true)]
    [InlineData(OperationKind.Steam, 61, false, true, true)]
    [InlineData(OperationKind.Maintenance, 61, false, true, true)]
    [InlineData(OperationKind.UpdateCheck, 61, false, true, false)]
    [InlineData(OperationKind.Other, 61, false, true, false)]
    [InlineData(OperationKind.Install, 59, false, true, false)]
    [InlineData(OperationKind.Install, 61, true, true, false)]
    [InlineData(OperationKind.Install, 61, false, false, false)]
    public void ShouldNotify_OnlyForLongRunsTheyMissed(OperationKind kind, int seconds, bool active, bool enabled, bool expected) =>
        Assert.Equal(expected, NotificationService.ShouldNotify(kind, TimeSpan.FromSeconds(seconds), active, enabled));

    [Fact]
    public void Describe_Success_SaysWhatToDoNext()
    {
        var note = NotificationService.Describe(OperationKind.Install, "Install", new OperationResult(OperationOutcome.Succeeded));

        Assert.Equal(new Notification("Install finished", "GAMMA is installed. Press Play to start."), note);
    }

    [Fact]
    public void Describe_Failure_UsesTheHeadline()
    {
        var friendly = new UserFacingError(FailureKind.DiskFull, "The disk is full.", "Free up space.", "", null, true);
        var result = new OperationResult(OperationOutcome.Failed, new IOException("x"), friendly);

        var note = NotificationService.Describe(OperationKind.Update, "Update", result);

        Assert.Equal(new Notification("Update failed", "The disk is full. Open the app to fix it and resume."), note);
    }

    [Fact]
    public void Describe_Cancelled_SaysItCanResume()
    {
        var note = NotificationService.Describe(OperationKind.Install, "Install", new OperationResult(OperationOutcome.Cancelled));

        Assert.Equal("Install stopped", note.Title);
        Assert.Contains("resume", note.Body);
    }

    [Fact]
    public void Describe_OtherKinds_UseTheRunName() =>
        Assert.Equal(
            "Verify files finished",
            NotificationService.Describe(OperationKind.Maintenance, "Verify files", new OperationResult(OperationOutcome.Succeeded)).Title
        );

    [Fact]
    public void Arguments_NameTheAppAndOptionalIcon()
    {
        var note = new Notification("Install finished", "Body");

        Assert.Equal(["-a", "Stalker GAMMA", "Install finished", "Body"], NotificationService.Arguments(note, null));
        Assert.Equal(
            ["-a", "Stalker GAMMA", "-i", "/icon.png", "Install finished", "Body"],
            NotificationService.Arguments(note, "/icon.png")
        );
    }

    [Fact]
    public async Task ALongRunWhileAway_SendsOneNotification()
    {
        var service = Create();
        service.IsWindowActive = false;

        await RunFor(TimeSpan.FromMinutes(5), OperationKind.Install, fail: true);

        var psi = Assert.Single(_launched);
        Assert.Equal("/usr/bin/notify-send", psi.FileName);
        Assert.False(psi.UseShellExecute);
        Assert.Contains("Install failed", psi.ArgumentList);
    }

    [Fact]
    public async Task ARunWhileWatching_SendsNothing()
    {
        Create().IsWindowActive = true;

        await RunFor(TimeSpan.FromMinutes(5), OperationKind.Install);

        Assert.Empty(_launched);
    }

    [Fact]
    public async Task TurnedOff_SendsNothing()
    {
        _shell.GuiSettings.Current.NotifyOnFinish = false;
        Create().IsWindowActive = false;

        await RunFor(TimeSpan.FromMinutes(5), OperationKind.Install);

        Assert.Empty(_launched);
    }

    [Fact]
    public async Task WithoutNotifySend_SendsNothing()
    {
        _notifySend = null;
        Create().IsWindowActive = false;

        await RunFor(TimeSpan.FromMinutes(5), OperationKind.Install);

        Assert.Empty(_launched);
    }

    [Fact]
    public async Task ALaunchFailure_IsSwallowed()
    {
        var service = new NotificationService(
            _shell.Runner,
            _shell.GuiSettings,
            _shell.Log,
            _time,
            _ => "/usr/bin/notify-send",
            _ => throw new System.ComponentModel.Win32Exception("not executable")
        )
        {
            IsWindowActive = false,
        };

        await RunFor(TimeSpan.FromMinutes(5), OperationKind.Update);

        Assert.False(_shell.Runner.IsBusy);
    }

    [Fact]
    public void Describe_PrefersTheRunsSummary()
    {
        var result = new OperationResult(
            OperationOutcome.Failed,
            Summary: new RunSummary(null, "Steam setup did not finish", "GAMMA is installed.", IsWarning: true)
        );

        var note = NotificationService.Describe(OperationKind.Install, "Install GAMMA", result);

        Assert.Equal("Steam setup did not finish", note.Title);
        Assert.Equal("GAMMA is installed.", note.Body);
    }
}
