using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public class AppPathsTests
{
    private static Func<string, string?> Env(Dictionary<string, string?> values) =>
        name => values.GetValueOrDefault(name);

    [Fact]
    public void Override_IsHonouredAndMadeAbsolute()
    {
        var dir = AppPaths.ResolveConfigDir(
            Env(new() { [AppPaths.ConfigDirVariable] = "portable/config", ["HOME"] = "/home/me" }),
            "/home/me/.config",
            _ => true
        );

        Assert.Equal(Path.GetFullPath("portable/config"), dir);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyOverride_FallsBackToApplicationData(string? value)
    {
        var dir = AppPaths.ResolveConfigDir(
            Env(new() { [AppPaths.ConfigDirVariable] = value }),
            "/home/me/.config",
            _ => true
        );

        Assert.Equal("/home/me/.config/stalker-gamma", dir);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative-xdg")]
    [InlineData(null)]
    public void EmptyOrRelativeApplicationData_UsesHomeConfig(string? appData)
    {
        var dir = AppPaths.ResolveConfigDir(Env(new() { ["HOME"] = "/home/me" }), appData, _ => true);

        Assert.Equal("/home/me/.config/stalker-gamma", dir);
    }

    [Fact]
    public void NothingUsable_FallsBackToTheTempFolder()
    {
        var dir = AppPaths.ResolveConfigDir(Env(new() { ["HOME"] = "relative-home" }), "", _ => true);

        Assert.Equal(Path.Join(Path.GetTempPath(), "stalker-gamma"), dir);
        Assert.True(Path.IsPathFullyQualified(dir));
    }

    [Fact]
    public void UncreatableCandidates_AreSkipped()
    {
        var dir = AppPaths.ResolveConfigDir(
            Env(new() { ["HOME"] = "/home/me" }),
            "/read-only/.config",
            path => !path.StartsWith("/read-only", StringComparison.Ordinal)
        );

        Assert.Equal("/home/me/.config/stalker-gamma", dir);
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("rel", "rel", "rel")]
    [InlineData("", "", "")]
    public void TheResultIsNeverRelative(string? overrideDir, string? appData, string? home)
    {
        var dir = AppPaths.ResolveConfigDir(
            Env(new() { [AppPaths.ConfigDirVariable] = overrideDir, ["HOME"] = home }),
            appData,
            _ => true
        );

        Assert.True(Path.IsPathFullyQualified(dir));
    }

    [Fact]
    public void FilePaths_LiveInTheConfigFolder()
    {
        Assert.Equal(Path.Join(AppPaths.ConfigDir, "settings.json"), AppPaths.SettingsPath);
        Assert.Equal(Path.Join(AppPaths.ConfigDir, "gui-settings.json"), AppPaths.GuiSettingsPath);
        Assert.Equal(
            Path.Join(AppPaths.ConfigDir, "logs", "stalker-gamma-gui.log"),
            AppPaths.LogFilePath
        );
    }
}
