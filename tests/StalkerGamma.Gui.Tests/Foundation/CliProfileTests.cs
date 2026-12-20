using System.Text.Json;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Tests.Foundation;

public class CliProfileTests
{
    private static CliProfile Sample() =>
        new()
        {
            Active = true,
            ProfileName = "Main",
            Anomaly = "/games/anomaly",
            Gamma = "/games/gamma",
            Cache = "/games/cache",
            Mo2Profile = "Custom",
            DownloadThreads = 6,
            ModListUrl = "https://example.com/modlist.txt",
            ExtensionData = new() { ["FutureFlag"] = JsonDocument.Parse("true").RootElement },
        };

    [Fact]
    public void Clone_CopiesEveryFieldIncludingUnknownKeys()
    {
        var original = Sample();

        var copy = original.Clone();

        Assert.NotSame(original, copy);
        Assert.Equal(
            CliSettings.Serialize(new CliSettings { Profiles = [original] }),
            CliSettings.Serialize(new CliSettings { Profiles = [copy] })
        );
        Assert.NotSame(original.ExtensionData, copy.ExtensionData);
    }

    [Fact]
    public void CopyFrom_OverwritesTheTarget()
    {
        var target = new CliProfile();

        target.CopyFrom(Sample());

        Assert.Equal("Main", target.ProfileName);
        Assert.Equal("/games/gamma", target.Gamma);
        Assert.Equal(6, target.DownloadThreads);
        Assert.True(target.ExtensionData!["FutureFlag"].GetBoolean());
    }

    [Fact]
    public void InvalidPathFields_ListsEmptyAndRelativeFolders()
    {
        var p = new CliProfile { Anomaly = "gamma/anomaly", Gamma = "", Cache = "/abs/cache" };

        Assert.Equal(["Anomaly", "GAMMA"], p.InvalidPathFields());
    }

    [Fact]
    public void InvalidPathFields_IsEmptyForAbsoluteFolders()
    {
        Assert.Empty(Sample().InvalidPathFields());
    }

    [Theory]
    [InlineData("G.A.M.M.A", true)]
    [InlineData("My Profile", true)]
    [InlineData("$1 profile", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("up..", false)]
    [InlineData("tab\there", false)]
    [InlineData(null, false)]
    public void IsValidMo2ProfileName(string? name, bool valid)
    {
        Assert.Equal(valid, CliProfile.IsValidMo2ProfileName(name));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(20, 20)]
    [InlineData(21, 20)]
    public void ClampDownloadThreads(int value, int expected)
    {
        Assert.Equal(expected, CliProfile.ClampDownloadThreads(value));
    }
}
