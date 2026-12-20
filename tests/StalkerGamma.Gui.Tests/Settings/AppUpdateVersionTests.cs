using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Settings;

public class AppUpdateVersionTests
{
    [Theory]
    [InlineData("v0.3.0", "0.2.0")]
    [InlineData("0.2.1", "0.2.0")]
    [InlineData("v1.0", "0.9.9")]
    [InlineData("v0.3.0-rc1", "0.2.0")]
    [InlineData("v0.3.0", "0.3.0-rc1")]
    [InlineData("v0.3.0-rc2", "0.3.0-rc1")]
    [InlineData("v0.3.0-rc10", "0.3.0-rc9")]
    [InlineData("v0.3.0-rc.2", "0.3.0-rc.1")]
    [InlineData("v0.3.0-rc", "0.3.0-beta")]
    [InlineData("V0.3.0+abc", "0.2.0")]
    public void Newer_release_is_offered(string tag, string current) =>
        Assert.True(AppUpdateService.IsNewer(tag, current));

    [Theory]
    [InlineData("v0.2.0", "0.2.0")]
    [InlineData("v0.2", "0.2.0")]
    [InlineData("v0.1.9", "0.2.0")]
    [InlineData("v0.3.0-rc1", "0.3.0")]
    [InlineData("v0.3.0-rc1", "0.3.0-rc1")]
    [InlineData("v0.3.0-rc1", "0.3.0-rc2")]
    [InlineData("v0.2.0", "0.2.0+0123abc")]
    public void Same_or_older_release_is_not_offered(string tag, string current) =>
        Assert.False(AppUpdateService.IsNewer(tag, current));

    [Theory]
    [InlineData("", "0.2.0")]
    [InlineData("nightly", "0.2.0")]
    [InlineData("v0.3.0-", "0.2.0")]
    [InlineData("v0.3.0", "")]
    public void Unreadable_versions_are_never_newer(string tag, string current) =>
        Assert.False(AppUpdateService.IsNewer(tag, current));

    [Fact]
    public void Current_version_has_no_build_metadata() =>
        Assert.DoesNotContain('+', AppUpdateService.CurrentVersion);
}
