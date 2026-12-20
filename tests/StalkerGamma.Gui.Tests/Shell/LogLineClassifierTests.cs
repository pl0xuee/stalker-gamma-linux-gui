using StalkerGamma.Gui.Services.Shell;

namespace StalkerGamma.Gui.Tests.Shell;

public class LogLineClassifierTests
{
    [Theory]
    [InlineData("Install failed: connection reset", LogLineKind.Error)]
    [InlineData("Unexpected error: something broke", LogLineKind.Error)]
    [InlineData("3 errors while extracting", LogLineKind.Error)]
    [InlineData("System.Net.Http.HttpRequestException: timed out", LogLineKind.Error)]
    [InlineData("Unhandled exception in the engine", LogLineKind.Error)]
    [InlineData("Warning: the cache folder is on a slow disk", LogLineKind.Warning)]
    [InlineData("Install finished", LogLineKind.Success)]
    [InlineData("All done", LogLineKind.Success)]
    [InlineData("Checksum OK", LogLineKind.Success)]
    [InlineData("Downloading Anomaly (2 of 4)", LogLineKind.Normal)]
    [InlineData("Looks ok to me", LogLineKind.Normal)]
    [InlineData("Terrorist base patch", LogLineKind.Normal)]
    [InlineData("Warnings are listed in the log", LogLineKind.Normal)]
    public void Classify_ReadsWhatTheLineReports(string text, LogLineKind expected) =>
        Assert.Equal(expected, LogLineClassifier.Classify(text));

    [Theory]
    [InlineData("Update failed: download finished with errors")]
    [InlineData("Warning: retry failed")]
    public void Errors_WinOverWarningsAndSuccess(string text) =>
        Assert.Equal(LogLineKind.Error, LogLineClassifier.Classify(text));

    [Fact]
    public void Warnings_WinOverSuccess() =>
        Assert.Equal(LogLineKind.Warning, LogLineClassifier.Classify("Warning: done with skipped files"));

    [Fact]
    public void Parse_SplitsTheTimestamp()
    {
        var line = LogLineClassifier.Parse("[09:41:07] Install failed: disk full");

        Assert.Equal("09:41:07", line.Time);
        Assert.Equal("Install failed: disk full", line.Message);
        Assert.True(line.IsError);
        Assert.True(line.HasTime);
        Assert.Equal("[09:41:07] Install failed: disk full", line.ToString());
    }

    [Fact]
    public void Parse_KeepsMultiLineMessagesWhole()
    {
        var line = LogLineClassifier.Parse("[09:41:07] Unexpected error: boom\n   at Some.Method()");

        Assert.Equal("Unexpected error: boom\n   at Some.Method()", line.Message);
    }

    [Fact]
    public void Parse_LeavesUnstampedLinesAsTheyAre()
    {
        var line = LogLineClassifier.Parse("plain text [12:00:00]");

        Assert.False(line.HasTime);
        Assert.Equal("plain text [12:00:00]", line.Message);
        Assert.Equal("plain text [12:00:00]", line.ToString());
        Assert.Equal(LogLineKind.Normal, line.Kind);
    }
}
