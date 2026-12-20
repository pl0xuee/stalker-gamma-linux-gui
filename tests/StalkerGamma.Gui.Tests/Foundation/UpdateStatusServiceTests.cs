using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class UpdateStatusServiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ManualTime _time = new();
    private readonly LogService _log;

    public UpdateStatusServiceTests() => _log = new LogService(_dir.Join("gui.log"));

    public void Dispose() => _dir.Dispose();

    private GuiSettingsService Gui() => new(_log, _dir.Join("gui-settings.json"));

    [Fact]
    public void NeverChecked_IsNever()
    {
        var status = new UpdateStatusService(Gui(), _log, _time);

        Assert.Equal(UpdateCheckOutcome.Never, status.LastOutcome);
        Assert.Null(status.LastCheckedUtc);
        Assert.Equal(0, status.PendingCount);
    }

    [Fact]
    public async Task CheckResult_IsKeptAcrossRestarts()
    {
        var gui = Gui();
        var status = new UpdateStatusService(gui, _log, _time);

        status.ReportGammaCheckStarted();
        Assert.True(status.IsChecking);
        status.ReportGammaChecked(3);
        status.ReportAppChecked(new AppUpdateInfo("2.0.0", "https://example.invalid/release"));
        await gui.SaveAsync();

        var restarted = new UpdateStatusService(Gui(), _log, _time);
        Assert.Equal(UpdateCheckOutcome.UpdatesAvailable, restarted.LastOutcome);
        Assert.Equal(3, restarted.PendingCount);
        Assert.Equal(_time.Now, restarted.LastCheckedUtc);
        Assert.Equal(_time.Now, restarted.LastAppCheckUtc);
        Assert.False(status.IsChecking);
    }

    [Fact]
    public void Failure_KeepsTheLastSuccessfulCheckTime()
    {
        var status = new UpdateStatusService(Gui(), _log, _time);
        status.ReportGammaChecked(0);
        var checkedAt = status.LastCheckedUtc;
        _time.Advance(TimeSpan.FromHours(6));

        status.ReportGammaCheckFailed("The connection dropped.");

        Assert.Equal(UpdateCheckOutcome.Failed, status.LastOutcome);
        Assert.Equal("The connection dropped.", status.LastError);
        Assert.Equal(checkedAt, status.LastCheckedUtc);
    }

    [Fact]
    public void ApplyingUpdates_ClearsThePendingCount()
    {
        var status = new UpdateStatusService(Gui(), _log, _time);
        status.ReportGammaChecked(5);
        var changes = 0;
        status.Changed += () => changes++;

        status.ReportUpdatesApplied();

        Assert.Equal(0, status.PendingCount);
        Assert.Equal(UpdateCheckOutcome.UpToDate, status.LastOutcome);
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task FoundAppUpdate_IsKeptAcrossRestarts()
    {
        var gui = Gui();
        var status = new UpdateStatusService(gui, _log, _time);

        var release = new AppUpdateInfo("999.0.0", "https://example.invalid/release", "https://example.invalid/app", "abc");
        status.ReportAppChecked(release);
        await gui.SaveAsync();

        var restarted = new UpdateStatusService(Gui(), _log, _time);
        Assert.Equal(release, restarted.AppUpdate);
    }

    [Fact]
    public async Task AppUpdate_IsForgottenOnceUpToDate()
    {
        var gui = Gui();
        var status = new UpdateStatusService(gui, _log, _time);
        status.ReportAppChecked(new AppUpdateInfo("999.0.0", "https://example.invalid/release"));

        status.ReportAppChecked(null);
        await gui.SaveAsync();

        Assert.Null(new UpdateStatusService(Gui(), _log, _time).AppUpdate);
    }

    [Fact]
    public async Task SavedAppUpdate_ThisBuildAlreadyHas_IsNotShown()
    {
        var gui = Gui();
        gui.Current.AvailableAppVersion = "0.0.1";
        gui.Current.AvailableAppReleaseUrl = "https://example.invalid/old";
        await gui.SaveAsync();

        Assert.Null(new UpdateStatusService(Gui(), _log, _time).AppUpdate);
    }
}
