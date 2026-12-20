using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Stalker.Gamma.GammaInstallerServices;
using Stalker.Gamma.GammaInstallerServices.GammaInstaller;
using Stalker.Gamma.Models;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Updates;

namespace StalkerGamma.Gui.Tests.Updates;

public sealed class UpdateCheckCoordinatorTests : IDisposable
{
    private sealed class ReadyUtilities : IUtilitiesReady
    {
        public (bool IsReady, string Reason) Check() => (true, "");
    }

    private readonly TempDir _dir = new();
    private readonly LogService _log;
    private readonly GuiSettingsService _gui;
    private readonly UpdateStatusService _status;
    private ServiceProvider? _sp;

    public UpdateCheckCoordinatorTests()
    {
        _log = new LogService(_dir.Join("gui.log"));
        _gui = new GuiSettingsService(_log, _dir.Join("gui-settings.json"));
        _status = new UpdateStatusService(_gui, _log);
        var profile = new CliProfile
        {
            ProfileName = "GAMMA",
            Active = true,
            Anomaly = _dir.Join("anomaly"),
            Gamma = _dir.Join("gamma"),
            Cache = _dir.Join("cache"),
        };
        new CliSettings { Profiles = [profile] }.Save(_dir.Join("settings.json"));
    }

    public void Dispose()
    {
        _sp?.Dispose();
        _dir.Dispose();
    }

    /// <summary>A coordinator whose checks fail with <paramref name="error"/>.</summary>
    private UpdateCheckCoordinator Failing(Exception error)
    {
        _sp = new ServiceCollection()
            .AddGuiHttpClient()
            .AddScoped<IGammaInstaller>(_ => throw error)
            .BuildServiceProvider();
        var settings = new SettingsService(new StalkerGammaSettings(), _gui, _log, _dir.Join("settings.json"), _ => null);
        var runner = new OperationRunner(_sp, settings, _log, new ReadyUtilities(), new GammaProgress());
        var factory = _sp.GetRequiredService<IHttpClientFactory>();
        var checks = new UpdateCheckService(
            new GetRemoteGitRepoCommit(factory),
            new GammaChangelogService(factory, _log),
            _log
        );
        return new UpdateCheckCoordinator(runner, settings, checks, _status);
    }

    [Fact]
    public async Task QuietFailure_KeepsWhatTheLastCheckFound()
    {
        _status.ReportGammaChecked(7);
        var coordinator = Failing(new HttpRequestException("No route to host"));

        var outcome = await coordinator.CheckAsync(quiet: true);

        Assert.Equal(OperationOutcome.Failed, outcome);
        Assert.False(coordinator.IsChecking);
        Assert.Null(coordinator.Failure);
        Assert.Equal(UpdateCheckOutcome.UpdatesAvailable, _status.LastOutcome);
        Assert.Equal(7, _status.PendingCount);
        Assert.Null(_status.LastError);
    }

    [Fact]
    public async Task NetworkFailure_IsWordedForACheck()
    {
        var coordinator = Failing(new HttpRequestException("No route to host"));

        await coordinator.CheckAsync(quiet: false);

        var failure = Assert.IsType<UserFacingError>(coordinator.Failure);
        Assert.Equal("GAMMA's update servers couldn't be reached", failure.Title);
        Assert.Equal("Check your connection, then try again.", failure.Message);
        Assert.False(failure.CanResume);
        Assert.Equal(UpdateCheckOutcome.Failed, _status.LastOutcome);
        Assert.Equal(
            "GAMMA's update servers couldn't be reached. Check your connection, then try again.",
            _status.LastError
        );
    }

    [Fact]
    public void OtherFailures_AreNotToldToResume()
    {
        var disk = FailureAdvisor.Describe(new IOException("No space left on device"));

        var described = UpdateCheckCoordinator.DescribeFailure(disk);

        Assert.DoesNotContain("Resume", described.Message, StringComparison.Ordinal);
        Assert.EndsWith("then try again.", described.Message, StringComparison.Ordinal);
    }
}
