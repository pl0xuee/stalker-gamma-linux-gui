using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Install;

namespace StalkerGamma.Gui.Tests.Install;

public sealed class InstallFlowTests
{
    private static readonly OperationResult Succeeded = new(OperationOutcome.Succeeded);
    private static readonly OperationResult Cancelled = new(OperationOutcome.Cancelled);

    [Theory]
    [InlineData(true, true, true, InstallHeroState.Running)]
    [InlineData(true, false, false, InstallHeroState.Running)]
    [InlineData(false, true, true, InstallHeroState.Resume)]
    [InlineData(false, true, false, InstallHeroState.Resume)]
    [InlineData(false, false, true, InstallHeroState.Installed)]
    [InlineData(false, false, false, InstallHeroState.Fresh)]
    public void SelectHero_PrefersARunThenAResumeThenTheInstall(
        bool running,
        bool hasResume,
        bool installed,
        InstallHeroState expected
    )
    {
        Assert.Equal(expected, InstallFlow.SelectHero(running, hasResume, installed));
    }

    [Fact]
    public void Map_SteamFailureSaysGammaIsInstalled()
    {
        var result = Failed(FailureKind.Unknown, "Steam couldn't be closed", "Close Steam and try again.");

        var outcome = InstallFlow.Map(InstallAction.Gamma, InstallPhase.Steam, result, canResume: false);

        Assert.Equal(InstallOutcomeKind.SteamIncomplete, outcome.Kind);
        Assert.Equal(CalloutSeverity.Warning, outcome.Severity);
        Assert.Equal(InstallFlow.SteamIncompleteTitle, outcome.Title);
        Assert.Equal("Steam couldn't be closed. Close Steam and try again. Finish it on the Steam page.", outcome.Message);
        Assert.Equal("detail", outcome.Detail);
        Assert.True(outcome.FinishOnSteam);
        Assert.False(outcome.FixInSettings);
    }

    [Fact]
    public void Map_SteamCancelStillSaysGammaIsInstalled()
    {
        var outcome = InstallFlow.Map(InstallAction.Gamma, InstallPhase.Steam, Cancelled, canResume: false);

        Assert.Equal(InstallOutcomeKind.SteamIncomplete, outcome.Kind);
        Assert.Equal(InstallFlow.SteamIncompleteTitle, outcome.Title);
        Assert.Equal("You cancelled it. Finish it on the Steam page.", outcome.Message);
    }

    [Fact]
    public void Map_SteamNotReadyAfterASuccessfulInstall()
    {
        var outcome = InstallFlow.Map(
            InstallAction.Gamma,
            InstallPhase.Steam,
            Succeeded,
            canResume: false,
            steamSkippedReason: "Steam isn't installed"
        );

        Assert.Equal(InstallOutcomeKind.SteamIncomplete, outcome.Kind);
        Assert.Equal("Steam isn't installed. Finish it on the Steam page.", outcome.Message);
        Assert.True(outcome.FinishOnSteam);
    }

    [Fact]
    public void Map_SuccessNamesTheSteamShortcut()
    {
        var outcome = InstallFlow.Map(
            InstallAction.Gamma,
            InstallPhase.Steam,
            Succeeded,
            canResume: false,
            steamAppName: "S.T.A.L.K.E.R. G.A.M.M.A."
        );

        Assert.Equal(InstallOutcomeKind.Installed, outcome.Kind);
        Assert.Equal(CalloutSeverity.Success, outcome.Severity);
        Assert.Equal("GAMMA is installed and in Steam", outcome.Title);
        Assert.Equal("Open Steam and press Play on S.T.A.L.K.E.R. G.A.M.M.A.", outcome.Message);
        Assert.Equal(
            "Open Steam and press Play on GAMMA.",
            InstallFlow.Map(InstallAction.Gamma, InstallPhase.Steam, Succeeded, false, steamAppName: "GAMMA").Message
        );
    }

    [Fact]
    public void Map_SuccessWithoutSteamPointsToTheSteamPage()
    {
        var outcome = InstallFlow.Map(InstallAction.Gamma, InstallPhase.Install, Succeeded, canResume: false);

        Assert.Equal(InstallOutcomeKind.Installed, outcome.Kind);
        Assert.Equal("GAMMA is installed", outcome.Title);
        Assert.False(outcome.FinishOnSteam);
    }

    [Fact]
    public void Map_AnomalyOnlySuccess()
    {
        var outcome = InstallFlow.Map(InstallAction.AnomalyOnly, InstallPhase.Install, Succeeded, canResume: false);

        Assert.Equal(InstallOutcomeKind.AnomalyInstalled, outcome.Kind);
        Assert.Equal("Anomaly is installed", outcome.Title);
    }

    [Fact]
    public void Map_CloudflareFailureOffersSettings()
    {
        var result = Failed(FailureKind.Cloudflare, "ModDB blocked the download", "Paste your ModDB cookie in Settings", canResume: true);

        var outcome = InstallFlow.Map(InstallAction.Gamma, InstallPhase.Install, result, canResume: true);

        Assert.Equal(InstallOutcomeKind.Failed, outcome.Kind);
        Assert.Equal(CalloutSeverity.Danger, outcome.Severity);
        Assert.Equal("ModDB blocked the download", outcome.Title);
        Assert.Equal(
            "Paste your ModDB cookie in Settings. Then press Resume to continue where it stopped.",
            outcome.Message
        );
        Assert.True(outcome.FixInSettings);
        Assert.False(outcome.FinishOnSteam);
    }

    [Fact]
    public void Map_UnknownFailureOffersAPlainRetry()
    {
        var result = Failed(FailureKind.Unknown, "Something went wrong", "Archive ModOrganizer.7z not found", canResume: true);

        var outcome = InstallFlow.Map(InstallAction.Gamma, InstallPhase.Install, result, canResume: true);

        Assert.Equal(
            "Archive ModOrganizer.7z not found. Press Resume to try again from where it stopped.",
            outcome.Message
        );
    }

    [Fact]
    public void Map_FailureWithoutAResumeFileDoesNotMentionResume()
    {
        var result = Failed(FailureKind.DiskFull, "The disk is full", "Free up space and start again.", canResume: true);

        var outcome = InstallFlow.Map(InstallAction.Gamma, InstallPhase.Install, result, canResume: false);

        Assert.Equal("Free up space and start again.", outcome.Message);
        Assert.False(outcome.FixInSettings);
    }

    [Fact]
    public void Map_FailureWithoutAFriendlyErrorIsDescribed()
    {
        var result = new OperationResult(OperationOutcome.Failed, new InvalidOperationException("boom"));

        var outcome = InstallFlow.Map(InstallAction.Gamma, InstallPhase.Install, result, canResume: false);

        Assert.Equal(InstallOutcomeKind.Failed, outcome.Kind);
        Assert.False(string.IsNullOrWhiteSpace(outcome.Title));
    }

    [Theory]
    [InlineData(InstallAction.Gamma, true, "Install paused")]
    [InlineData(InstallAction.Gamma, false, "Install cancelled")]
    [InlineData(InstallAction.AnomalyOnly, false, "Anomaly install cancelled")]
    public void Map_CancelSaysWhetherItCanResume(InstallAction action, bool canResume, string title)
    {
        var outcome = InstallFlow.Map(action, InstallPhase.Install, Cancelled, canResume);

        Assert.Equal(InstallOutcomeKind.Cancelled, outcome.Kind);
        Assert.Equal(CalloutSeverity.Info, outcome.Severity);
        Assert.Equal(title, outcome.Title);
    }

    [Fact]
    public void Map_ArchiveFailureSaysTheArchiveCouldNotBeUnpacked()
    {
        var result = Failed(FailureKind.Unknown, "Something failed", "offline.tar has no cache files in it.");

        var outcome = InstallFlow.Map(InstallAction.Gamma, InstallPhase.Archive, result, canResume: false);

        Assert.Equal(InstallOutcomeKind.Failed, outcome.Kind);
        Assert.Equal("The offline archive couldn't be unpacked", outcome.Title);
        Assert.Equal("offline.tar has no cache files in it.", outcome.Message);
        Assert.Equal(
            "Unpacking stopped",
            InstallFlow.Map(InstallAction.Gamma, InstallPhase.Archive, Cancelled, canResume: false).Title
        );
    }

    private static OperationResult Failed(FailureKind kind, string title, string message, bool canResume = false) =>
        new(
            OperationOutcome.Failed,
            new InvalidOperationException(message),
            new UserFacingError(kind, title, message, "detail", null, canResume)
        );
}
