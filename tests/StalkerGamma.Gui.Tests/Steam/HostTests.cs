using System.Runtime.Versioning;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Steam;

public sealed class HostTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Theory]
    [InlineData("SteamAppId", "3000000000")]
    [InlineData("SteamGameId", "1")]
    [InlineData("STEAM_COMPAT_APP_ID", "1")]
    [InlineData("GAMESCOPE_WAYLAND_DISPLAY", "gamescope-0")]
    [InlineData("XDG_CURRENT_DESKTOP", "gamescope")]
    public void StartedBySteam_SeesSteamsVariables(string name, string value)
    {
        Assert.True(SteamSession.StartedBySteam(n => n == name ? value : null));
    }

    [Fact]
    public void StartedBySteam_DesktopSession_IsFalse()
    {
        var env = new Dictionary<string, string> { ["XDG_CURRENT_DESKTOP"] = "KDE", ["SteamAppId"] = "", ["SteamGameId"] = "0" };

        Assert.False(SteamSession.StartedBySteam(env.GetValueOrDefault));
    }

    [Theory]
    [InlineData("plain/path-1.0", "plain/path-1.0")]
    [InlineData("", "''")]
    [InlineData("My Games", "'My Games'")]
    [InlineData("it's", "'it'\\''s'")]
    [InlineData("$HOME", "'$HOME'")]
    public void ShellQuote_QuotesOnlyWhenNeeded(string input, string expected)
    {
        Assert.Equal(expected, HostCommands.ShellQuote(input));
    }

    [Theory]
    [InlineData("/home/s/Games/GAMMA", "~/Games/GAMMA")]
    [InlineData("/home/s", "~")]
    [InlineData("/home/stalker/x", "/home/stalker/x")]
    [InlineData("/mnt/GAMMA", "/mnt/GAMMA")]
    public void Tilde_ShortensOnlyTheHomeFolder(string path, string expected)
    {
        Assert.Equal(expected, HostCommands.Tilde(path, "/home/s/"));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Find_OnlyReturnsExecutables()
    {
        var plain = _dir.WriteFile("a/tool", "");
        var runnable = _dir.WriteFile("b/tool", "#!/bin/sh\n");
        File.SetUnixFileMode(runnable, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        Assert.Equal(runnable, HostCommands.Find("tool", $"{Path.GetDirectoryName(plain)}:{Path.GetDirectoryName(runnable)}"));
        Assert.Null(HostCommands.Find("tool", Path.GetDirectoryName(plain)));
    }
}
