using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Play;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Home;

public sealed class SteamLaunchServiceTests : IDisposable
{
    private sealed class FakeLauncher(params string[] working) : IDesktopLauncher
    {
        public List<(string Program, string[] Args)> Calls { get; } = [];

        public Task<LaunchResult> StartAsync(string program, IReadOnlyList<string> args, CancellationToken ct = default)
        {
            Calls.Add((program, [.. args]));
            return Task.FromResult(
                working.Contains(program) ? LaunchResult.Ok : new LaunchResult(false, $"{program} exited with code 3")
            );
        }
    }

    private static readonly ShortcutEntry Shortcut = new(3456789012, "S.T.A.L.K.E.R. G.A.M.M.A.", "/usr/bin/env", "/g", "");

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private SteamLaunchService Create(FakeLauncher launcher) =>
        new(launcher, new LogService(_dir.Join("logs", "gui.log")));

    [Theory]
    [InlineData(3456789012u, 14846795755745705984ul)]
    [InlineData(1u, 4328521728ul)]
    [InlineData(uint.MaxValue, 18446744069448138752ul)]
    public void GetGameId_PutsTheAppIdHighAndTheShortcutFlagLow(uint appId, ulong expected) =>
        Assert.Equal(expected, SteamLaunchService.GetGameId(appId));

    [Fact]
    public void RunGameUri_UsesTheGameId() =>
        Assert.Equal("steam://rungameid/14846795755745705984", SteamLaunchService.RunGameUri(3456789012));

    [Fact]
    public async Task Play_OpensTheSteamLinkWithTheDesktopHandler()
    {
        var launcher = new FakeLauncher("xdg-open");
        Assert.True(await Create(launcher).PlayAsync(Shortcut, TestContext.Current.CancellationToken));
        var call = Assert.Single(launcher.Calls);
        Assert.Equal("xdg-open", call.Program);
        Assert.Equal(["steam://rungameid/14846795755745705984"], call.Args);
    }

    [Fact]
    public async Task Play_FallsBackToTheSteamCommand()
    {
        var launcher = new FakeLauncher("steam");
        Assert.True(await Create(launcher).PlayAsync(Shortcut, TestContext.Current.CancellationToken));
        Assert.Equal(["xdg-open", "steam"], launcher.Calls.Select(c => c.Program));
        Assert.Equal(["steam://rungameid/14846795755745705984"], launcher.Calls[1].Args);
    }

    [Fact]
    public async Task Play_FailsWhenNeitherStarts()
    {
        var launcher = new FakeLauncher();
        Assert.False(await Create(launcher).PlayAsync(Shortcut, TestContext.Current.CancellationToken));
        Assert.Equal(2, launcher.Calls.Count);
    }

    [Theory]
    [InlineData("proton_experimental", "Proton Experimental")]
    [InlineData("proton_hotfix", "Proton Hotfix")]
    [InlineData("proton_9", "Proton 9.0")]
    [InlineData("proton_10", "Proton 10.0")]
    [InlineData("proton_63", "Proton 6.3")]
    [InlineData("proton_513", "Proton 5.13")]
    [InlineData("GE-Proton9-20", "GE-Proton9-20")]
    public void ValveDisplayName_MatchesSteamsNames(string internalName, string expected) =>
        Assert.Equal(expected, SteamStatusService.ValveDisplayName(internalName));
}
