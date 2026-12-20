using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Tests.Foundation;

public class TestEnvironmentTests
{
    [Fact]
    public void AppDataPath_IsInsideTheIsolatedTestFolder()
    {
        Assert.StartsWith(TestEnvironment.Root, CliSettings.AppDataPath);
        Assert.StartsWith(TestEnvironment.Root, CliSettings.SettingsPath);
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
