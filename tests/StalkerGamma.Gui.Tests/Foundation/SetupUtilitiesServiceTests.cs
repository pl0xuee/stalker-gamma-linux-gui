using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public class SetupUtilitiesServiceTests
{
    private static readonly string Bundled = Path.Join(
        Path.GetDirectoryName(AppContext.BaseDirectory),
        "resources",
        OperatingSystem.IsWindows() ? "7z.dll" : "7z.so"
    );

    [Fact]
    public void EnvironmentPath_WinsOverTheBundledLibrary()
    {
        var path = SetupUtilitiesService.ResolveSevenZipPath("/opt/7zip/7z.so", _ => true);

        Assert.Equal("/opt/7zip/7z.so", path);
    }

    [Fact]
    public void RelativeEnvironmentPath_IsMadeAbsolute()
    {
        var path = SetupUtilitiesService.ResolveSevenZipPath("lib/7z.so", _ => false);

        Assert.Equal(Path.GetFullPath("lib/7z.so"), path);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NoEnvironmentPath_UsesTheBundledLibrary(string? fromEnvironment)
    {
        var path = SetupUtilitiesService.ResolveSevenZipPath(fromEnvironment, p => p == Bundled);

        Assert.Equal(Bundled, path);
    }

    [Fact]
    public void NothingBundled_LetsTheLibrarySearchTheSystem()
    {
        Assert.Null(SetupUtilitiesService.ResolveSevenZipPath(null, _ => false));
    }
}
