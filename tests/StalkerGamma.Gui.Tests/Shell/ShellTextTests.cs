using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Shell;

namespace StalkerGamma.Gui.Tests.Shell;

public class ShellTextTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("One line", "One line")]
    [InlineData("  padded  ", "padded")]
    [InlineData("First\nSecond", "First")]
    [InlineData("\n \r\nAfter blanks\r\nmore", "After blanks")]
    [InlineData("Windows line\r\nnext", "Windows line")]
    public void FirstLine_TakesTheFirstNonBlankLine(string? text, string expected) =>
        Assert.Equal(expected, ShellText.FirstLine(text));

    [Fact]
    public void Title_IsTheAppNameWhenIdle() =>
        Assert.Equal("S.T.A.L.K.E.R. G.A.M.M.A.", ShellText.WindowTitle(false, 0.5, "Downloading"));

    [Fact]
    public void Title_LeadsWithProgressAndStageWhileBusy() =>
        Assert.Equal(
            "42% · Downloading mods — S.T.A.L.K.E.R. G.A.M.M.A.",
            ShellText.WindowTitle(true, 0.42, "Downloading mods")
        );

    [Fact]
    public void Title_DropsAnUnknownShare() =>
        Assert.Equal("Checking — S.T.A.L.K.E.R. G.A.M.M.A.", ShellText.WindowTitle(true, null, "Checking"));

    [Fact]
    public void Title_DropsAMissingStage() =>
        Assert.Equal("7% — S.T.A.L.K.E.R. G.A.M.M.A.", ShellText.WindowTitle(true, 0.07, " "));

    [Fact]
    public void Title_UsesOnlyTheStagesFirstLine() =>
        Assert.Equal("Extracting — S.T.A.L.K.E.R. G.A.M.M.A.", ShellText.WindowTitle(true, null, "Extracting\nfile.7z"));

    [Fact]
    public void Title_IsTheAppNameWhenBusyWithNothingToShow() =>
        Assert.Equal("S.T.A.L.K.E.R. G.A.M.M.A.", ShellText.WindowTitle(true, null, null));

    [Fact]
    public void StatusPercent_IsEmptyWhileUnknown()
    {
        Assert.Equal("", ShellText.StatusPercent(null));
        Assert.Equal("42%", ShellText.StatusPercent(0.42));
    }

    [Fact]
    public void Completed_NamesTheOutcome()
    {
        Assert.Equal("Install finished", ShellText.Completed("Install", new OperationResult(OperationOutcome.Succeeded)));
        Assert.Equal("Install cancelled", ShellText.Completed("Install", new OperationResult(OperationOutcome.Cancelled)));
    }

    [Fact]
    public void Completed_PrefersTheFriendlyTitle()
    {
        var friendly = new UserFacingError(FailureKind.DiskFull, "The disk is full", "Free up space.", "detail", null, true);
        var result = new OperationResult(OperationOutcome.Failed, new IOException("No space left on device"), friendly);

        Assert.Equal("Install failed: The disk is full", ShellText.Completed("Install", result));
    }

    [Fact]
    public void Completed_FallsBackToTheErrorsFirstLine()
    {
        var result = new OperationResult(OperationOutcome.Failed, new InvalidOperationException("Broke\n   at Stack.Trace()"));

        Assert.Equal("Update failed: Broke", ShellText.Completed("Update", result));
    }

    [Fact]
    public void Completed_NeverEndsInAnEmptyReason() =>
        Assert.Equal(
            "Update failed: something went wrong",
            ShellText.Completed("Update", new OperationResult(OperationOutcome.Failed))
        );

    [Theory]
    [InlineData(OperationOutcome.Succeeded, StatusState.Ok)]
    [InlineData(OperationOutcome.Cancelled, StatusState.Skipped)]
    [InlineData(OperationOutcome.Failed, StatusState.Failed)]
    public void CompletedState_MatchesTheOutcome(OperationOutcome outcome, StatusState expected) =>
        Assert.Equal(expected, ShellText.CompletedState(new OperationResult(outcome)));

    [Theory]
    [InlineData(PageKey.Install, OperationKind.Install, true)]
    [InlineData(PageKey.Install, OperationKind.AnomalyInstall, true)]
    [InlineData(PageKey.Updates, OperationKind.Update, true)]
    [InlineData(PageKey.Tools, OperationKind.Maintenance, true)]
    [InlineData(PageKey.Install, OperationKind.Update, false)]
    [InlineData(PageKey.Updates, OperationKind.UpdateCheck, false)]
    [InlineData(PageKey.Home, OperationKind.Install, false)]
    [InlineData(null, OperationKind.Install, false)]
    [InlineData(PageKey.Install, null, false)]
    public void PageShowsProgress_OnlyWhereThePageHasItsOwnPanel(PageKey? page, OperationKind? kind, bool expected) =>
        Assert.Equal(expected, ShellText.PageShowsProgress(page, kind));

    [Theory]
    [InlineData(0, null)]
    [InlineData(-1, null)]
    [InlineData(5, "5")]
    [InlineData(99, "99")]
    [InlineData(100, "99+")]
    public void Badge_IsHiddenForNoneAndCapped(int count, string? expected) =>
        Assert.Equal(expected, ShellText.Badge(count));

    [Theory]
    [InlineData(0, "UPDATES")]
    [InlineData(1, "UPDATES · 1 update available")]
    [InlineData(120, "UPDATES · 120 updates available")]
    public void UpdatesNavTip_SaysWhatTheDotCounts(int count, string expected) =>
        Assert.Equal(expected, ShellText.UpdatesNavTip("UPDATES", count));

    [Theory]
    [InlineData("0.2.0", "v0.2.0")]
    [InlineData("v0.3.1", "v0.3.1")]
    [InlineData(" V1.0.0 ", "v1.0.0")]
    public void Version_HasOneLeadingV(string version, string expected) =>
        Assert.Equal(expected, ShellText.Version(version));

    [Fact]
    public void LockMessage_SaysWhereToWatch()
    {
        Assert.Contains("Install", ShellText.LockMessage(OperationKind.Install));
        Assert.Contains("Updates", ShellText.LockMessage(OperationKind.Update));
        Assert.Contains("status bar", ShellText.LockMessage(null));
    }

    [Fact]
    public void CloseMessage_SaysWhatHappensToTheRun()
    {
        Assert.Contains("resumed from the Install page", ShellText.CloseMessage(OperationKind.Install));
        Assert.Contains("resumed from the Updates page", ShellText.CloseMessage(OperationKind.Update));
        Assert.StartsWith("Stop it and quit?", ShellText.CloseMessage(OperationKind.Other));
    }

    [Fact]
    public void Completed_PrefersTheRunsSummary()
    {
        var result = new OperationResult(
            OperationOutcome.Failed,
            Summary: new RunSummary("GAMMA is installed. Steam setup did not finish", "t", "b", IsWarning: true)
        );

        Assert.Equal("GAMMA is installed. Steam setup did not finish", ShellText.Completed("Install GAMMA", result));
        Assert.Equal(StatusState.Warning, ShellText.CompletedState(result));
    }
}
