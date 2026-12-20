using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public class TestEnvironmentTests
{
    [Fact]
    public void AppPaths_AreInsideTheIsolatedTestFolder()
    {
        Assert.Equal(TestEnvironment.AppDataDir, AppPaths.ConfigDir);
        Assert.StartsWith(TestEnvironment.Root, AppPaths.SettingsPath);
        Assert.StartsWith(TestEnvironment.Root, AppPaths.GuiSettingsPath);
        Assert.StartsWith(TestEnvironment.Root, AppPaths.LogFilePath);
    }

    [Fact]
    public void HomeAndConfigFolders_AreRedirected()
    {
        Assert.Equal(
            TestEnvironment.Home,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        );
        Assert.Equal(
            TestEnvironment.ConfigHome,
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
        );
        Assert.Equal(TestEnvironment.AppDataDir, Environment.GetEnvironmentVariable("STALKER_GAMMA_APPDATA"));
    }
}
