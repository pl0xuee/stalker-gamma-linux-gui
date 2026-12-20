using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Steam;

public sealed class SteamLaunchOptionsTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static readonly LaunchHost Everything = new(HasAvx: true, HasGameMode: true, HasMangoHud: true);
    private static readonly LaunchHost Nothing = new(HasAvx: false, HasGameMode: false, HasMangoHud: false);

    private const string Home = "/home/stalker";

    private static LaunchLine Build(SteamProfileChoice choice, LaunchHost host, params string[] paths) =>
        SteamLaunchOptions.Build(paths, Home, choice, host);

    [Fact]
    public void Build_InsideHome_IsJustTheCommand()
    {
        var line = Build(new SteamProfileChoice(), Everything, "/home/stalker/Games/Anomaly", "/home/stalker/Games/GAMMA");

        Assert.Equal("%command%", line.Text);
        Assert.Empty(line.Mounts);
    }

    [Fact]
    public void Build_OutsideHome_MountsEachFolder()
    {
        var line = Build(new SteamProfileChoice(), Everything, "/mnt/games/Anomaly", "/mnt/games/GAMMA");

        Assert.Equal("STEAM_COMPAT_MOUNTS=/mnt/games/Anomaly:/mnt/games/GAMMA %command%", line.Text);
        Assert.Equal(["/mnt/games/Anomaly", "/mnt/games/GAMMA"], line.Mounts);
    }

    [Fact]
    public void Build_PathWithSpaces_IsQuoted()
    {
        var line = Build(new SteamProfileChoice(), Everything, "/run/media/stalker/My Games/GAMMA");

        Assert.Equal("STEAM_COMPAT_MOUNTS='/run/media/stalker/My Games/GAMMA' %command%", line.Text);
    }

    [Fact]
    public void Build_PathWithColon_IsSkippedAndReported()
    {
        var line = Build(new SteamProfileChoice(), Everything, "/mnt/a:b/GAMMA");

        Assert.Equal("%command%", line.Text);
        Assert.Equal(["/mnt/a:b/GAMMA"], line.SkippedPaths);
    }

    [Fact]
    public void Build_LinkInHomeToAnotherDrive_MountsTheTarget()
    {
        var home = _dir.Join("home");
        var drive = _dir.Join("drive");
        Directory.CreateDirectory(Path.Join(drive, "GAMMA"));
        Directory.CreateDirectory(home);
        Directory.CreateSymbolicLink(Path.Join(home, "Games"), drive);

        var line = SteamLaunchOptions.Build([Path.Join(home, "Games", "GAMMA")], home, new SteamProfileChoice(), Nothing);

        Assert.Equal([Path.Join(drive, "GAMMA")], line.Mounts);
    }

    [Fact]
    public void Build_StraightInWithWrappers_PutsThemAroundTheCommand()
    {
        var choice = new SteamProfileChoice
        {
            LaunchMode = SteamLaunchMode.StraightIn,
            GameMode = true,
            MangoHud = true,
            ProtonLog = true,
        };

        var line = Build(choice, Everything);

        Assert.Equal("PROTON_LOG=1 gamemoderun mangohud %command% \"moshortcut://:Anomaly (DX11-AVX)\"", line.Text);
    }

    [Fact]
    public void Build_WrappersThatArentInstalled_AreLeftOut()
    {
        var choice = new SteamProfileChoice { GameMode = true, MangoHud = true };

        Assert.Equal("%command%", Build(choice, Nothing).Text);
    }

    [Fact]
    public void Build_StraightInWithoutAvx_PicksPlainDx11()
    {
        var choice = new SteamProfileChoice { LaunchMode = SteamLaunchMode.StraightIn };

        Assert.Equal("%command% \"moshortcut://:Anomaly (DX11)\"", Build(choice, Nothing).Text);
    }

    [Fact]
    public void Build_ExtraOptions_GoAfterTheCommand()
    {
        var choice = new SteamProfileChoice { ExtraLaunchOptions = "  -nointro " };

        Assert.Equal("%command% -nointro", Build(choice, Nothing).Text);
    }

    [Fact]
    public void Build_ExtraOptionsWithCommand_WrapIt()
    {
        var choice = new SteamProfileChoice { GameMode = true, ExtraLaunchOptions = "DXVK_HUD=fps %command% -nointro" };

        Assert.Equal("DXVK_HUD=fps gamemoderun %command% -nointro", Build(choice, Everything).Text);
    }

    [Theory]
    [InlineData(DxVariant.Auto, true, "Anomaly (DX11-AVX)")]
    [InlineData(DxVariant.Auto, false, "Anomaly (DX11)")]
    [InlineData(DxVariant.Dx11, true, "Anomaly (DX11)")]
    [InlineData(DxVariant.Dx10Avx, false, "Anomaly (DX10-AVX)")]
    [InlineData(DxVariant.Dx10, true, "Anomaly (DX10)")]
    public void RendererTitle_MatchesModOrganizerExecutables(DxVariant variant, bool hasAvx, string expected)
    {
        Assert.Equal(expected, SteamLaunchOptions.RendererTitle(variant, hasAvx));
    }

    [Fact]
    public void BuildLaunchOptions_UsesTheGivenHost()
    {
        var text = SteamIntegrationService.BuildLaunchOptions(
            ["/mnt/GAMMA"],
            Home,
            new SteamProfileChoice { GameMode = true },
            Nothing
        );

        Assert.Equal("STEAM_COMPAT_MOUNTS=/mnt/GAMMA %command%", text);
    }
}
