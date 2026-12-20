using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Updates;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Tests.Updates;

public sealed class UpdatesViewModelTests
{
    private static readonly UpdateRow Row = new(UpdateChange.New, "Arsenal", null, "arsenal.7z", null, false);
    private static readonly UpdateCheckResult Found = new([Row], [], []);

    private static UpdatesPageState Classify(
        bool installed = true,
        bool applying = false,
        bool checking = false,
        UpdateCheckResult? result = null,
        bool failed = false,
        bool cancelled = false,
        UpdateCheckOutcome last = UpdateCheckOutcome.Never
    ) => UpdatesViewModel.Classify(installed, applying, checking, result, failed, cancelled, last);

    [Fact]
    public void NothingKnown_IsNeverChecked() => Assert.Equal(UpdatesPageState.NeverChecked, Classify());

    [Fact]
    public void NotInstalled_WinsOverEverythingButARunningUpdate()
    {
        Assert.Equal(UpdatesPageState.NotInstalled, Classify(installed: false, checking: true, result: Found));
        Assert.Equal(UpdatesPageState.Applying, Classify(installed: false, applying: true));
    }

    [Fact]
    public void Checking_HidesTheLastResult() =>
        Assert.Equal(UpdatesPageState.Checking, Classify(checking: true, result: Found, failed: true));

    [Fact]
    public void Failure_IsShownOverAnOldOutcome() =>
        Assert.Equal(UpdatesPageState.CheckFailed, Classify(failed: true, last: UpdateCheckOutcome.UpToDate));

    [Fact]
    public void Result_DecidesBetweenUpdatesAndUpToDate()
    {
        Assert.Equal(UpdatesPageState.UpdatesFound, Classify(result: Found));
        Assert.Equal(UpdatesPageState.UpToDate, Classify(result: UpdateCheckResult.Empty));
    }

    [Fact]
    public void Cancelled_WithoutAResult()
    {
        Assert.Equal(UpdatesPageState.CheckCancelled, Classify(cancelled: true, last: UpdateCheckOutcome.UpToDate));
        Assert.Equal(UpdatesPageState.UpdatesFound, Classify(cancelled: true, result: Found));
    }

    [Theory]
    [InlineData(UpdateCheckOutcome.UpdatesAvailable, UpdatesPageState.FoundEarlier)]
    [InlineData(UpdateCheckOutcome.UpToDate, UpdatesPageState.UpToDate)]
    [InlineData(UpdateCheckOutcome.Failed, UpdatesPageState.NeverChecked)]
    [InlineData(UpdateCheckOutcome.Never, UpdatesPageState.NeverChecked)]
    public void EarlierSession_FallsBackToTheStoredOutcome(UpdateCheckOutcome last, UpdatesPageState expected) =>
        Assert.Equal(expected, Classify(last: last));

    [Theory]
    [InlineData(0, "Apply updates")]
    [InlineData(1, "Apply 1 update")]
    [InlineData(12, "Apply 12 updates")]
    public void ApplyLabel_CountsTheUpdates(int count, string expected) =>
        Assert.Equal(expected, UpdatesViewModel.ApplyLabel(count));

    [Fact]
    public void Apply_IsBlockedBeforeACheck() =>
        Assert.Equal("Check for updates first.", UpdatesViewModel.ApplyBlockedReason(false, false, false, false, 0));

    [Fact]
    public void Apply_BlockingReasons_MostPressingFirst()
    {
        Assert.Equal(Strings.FinishRunningOperation, UpdatesViewModel.ApplyBlockedReason(true, true, true, false, 0));
        Assert.Contains("install didn't finish", UpdatesViewModel.ApplyBlockedReason(false, true, true, true, 3));
        Assert.Contains("Close S.T.A.L.K.E.R.", UpdatesViewModel.ApplyBlockedReason(false, false, true, true, 3));
        Assert.Contains("up to date", UpdatesViewModel.ApplyBlockedReason(false, false, false, true, 0));
        Assert.Null(UpdatesViewModel.ApplyBlockedReason(false, false, false, true, 3));
    }

    [Theory]
    [InlineData("Error downloading from Gamma Setup Repo", "Error downloading from Gamma Setup Repo.")]
    [InlineData("Done. ", "Done.")]
    [InlineData("Really?", "Really?")]
    [InlineData("", "")]
    public void Sentence_EndsWithAFullStop(string text, string expected) =>
        Assert.Equal(expected, UpdatesViewModel.Sentence(text));

    [Theory]
    [InlineData("Check that you're online, then press Resume.", "Check that you're online, then press Try again.")]
    [InlineData("Free up space. Nothing is lost.", "Free up space. Nothing is lost.")]
    public void NextStep_PointsAtThisPagesButton(string advice, string expected) =>
        Assert.Equal(expected, UpdatesViewModel.NextStep(advice, "press Try again"));
}
