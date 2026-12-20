using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Steam;

public sealed class ProtontricksServiceTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Components_BaseHasTheCommunityGuideVerbs()
    {
        Assert.Equal(
            ["d3dcompiler_43", "d3dcompiler_47", "d3dx10", "d3dx11_43", "d3dx9", "vcrun2022"],
            ProtontricksService.Components(extras: false)
        );
    }

    [Fact]
    public void Components_WithExtras_AddsDx8vbAndQuartzLast()
    {
        var all = ProtontricksService.Components(extras: true);

        Assert.Equal(["dx8vb", "quartz"], all.Skip(ProtontricksService.BaseComponents.Length));
    }

    [Fact]
    public void ParseInstalled_MatchesWholeLinesOnly()
    {
        var installed = ProtontricksService.ParseInstalled(
            "# winetricks log\nd3dx9_43\r\nD3DCOMPILER_47\nExecuting w_do_call vcrun2022\n\n"
        );

        Assert.Contains("d3dx9_43", installed);
        Assert.Contains("d3dcompiler_47", installed);
        Assert.DoesNotContain("d3dx9", installed);
        Assert.DoesNotContain("vcrun2022", installed);
    }

    [Theory]
    [InlineData("protontricks (1.12.1)", "1.12.1")]
    [InlineData("protontricks (1.10.5.dev12+g3f0c)\n", "1.10.5.dev12+g3f0c")]
    [InlineData("command not found", null)]
    public void ParseVersion_ReadsTheVersionNumber(string output, string? expected)
    {
        Assert.Equal(expected, ProtontricksService.ParseVersion(output));
    }

    [Fact]
    public void MissingComponents_ReadsThePrefixLog()
    {
        var steam = new SteamInstallation(_dir.Path, "1");
        _dir.WriteFile("steamapps/compatdata/4000000000/pfx/winetricks.log", "d3dx9\nquartz\n");
        var service = new ProtontricksService(new LogService(_dir.Join("gui.log")));

        var missing = service.MissingComponents(steam, 4000000000, ["d3dx9", "dx8vb", "quartz", "vcrun2022"]);

        Assert.Equal(["dx8vb", "vcrun2022"], missing);
    }

    [Fact]
    public void MissingComponents_WithoutPrefix_IsEverything()
    {
        var steam = new SteamInstallation(_dir.Path, "1");
        var service = new ProtontricksService(new LogService(_dir.Join("gui.log")));

        Assert.Equal(["d3dx9", "quartz"], service.MissingComponents(steam, 1, ["d3dx9", "quartz"]));
    }

    [Fact]
    public void ManualCommand_UsesTheInstalledProtontricks()
    {
        var flatpak = new ProtontricksInfo(ProtontricksSource.Flatpak, "/usr/bin/flatpak", "1.12.1", []);

        Assert.Equal(
            "protontricks --no-bwrap 4000000000 -q d3dx9 quartz",
            ProtontricksService.ManualCommand(null, 4000000000, ["d3dx9", "quartz"])
        );
        Assert.Equal(
            "flatpak run com.github.Matoking.protontricks --no-bwrap 4000000000 -q d3dx9",
            ProtontricksService.ManualCommand(flatpak, 4000000000, ["d3dx9"])
        );
    }

    [Fact]
    public void Info_IsReadyOnlyWithEveryTool()
    {
        Assert.True(new ProtontricksInfo(ProtontricksSource.Native, "protontricks", null, []).Ready);
        Assert.False(new ProtontricksInfo(ProtontricksSource.Native, "protontricks", null, ["cabextract"]).Ready);
    }
}
