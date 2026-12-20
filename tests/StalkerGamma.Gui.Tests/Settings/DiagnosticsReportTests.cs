using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services.Desktop;

namespace StalkerGamma.Gui.Tests.Settings;

public class DiagnosticsReportTests
{
    private const string Home = "/home/stalker";
    private const string Cookie = "cf_clearance=Zx81secretvalue_9";

    private static DiagnosticsInput Input(
        CliProfile? profile = null,
        IReadOnlyList<string>? logLines = null,
        bool hasClearance = true
    ) =>
        new(
            "0.3.0",
            "SteamOS",
            "/home/stalker/.config/stalker-gamma",
            "/home/stalker/.config/stalker-gamma/settings.json",
            "/home/stalker/.config/stalker-gamma/gui-settings.json",
            "/home/stalker/.config/stalker-gamma/logs/gui.log",
            null,
            profile,
            UsesServer: false,
            HasClearance: hasClearance,
            logLines ?? [],
            [Cookie, "Zx81secretvalue_9"]
        );

    [Fact]
    public void Report_names_versions_os_and_paths_with_a_tilde()
    {
        var profile = new CliProfile
        {
            ProfileName = "Gamma",
            Anomaly = "/home/stalker/Games/GAMMA/anomaly",
            Gamma = "/home/stalker/Games/GAMMA/gamma",
            Cache = "/mnt/sd/cache",
        };

        var text = DiagnosticsReport.Build(Input(profile), Home);

        Assert.Contains("Stalker GAMMA GUI 0.3.0", text);
        Assert.Contains("Engine: stalker-gamma-cli ", text);
        Assert.Contains("OS: SteamOS", text);
        Assert.Contains("Running from: a local build", text);
        Assert.Contains("Settings: ~/.config/stalker-gamma/settings.json", text);
        Assert.Contains("Active profile: Gamma", text);
        Assert.Contains("  Anomaly: ~/Games/GAMMA/anomaly", text);
        Assert.Contains("  Cache: /mnt/sd/cache", text);
        Assert.DoesNotContain(Home, text);
    }

    [Fact]
    public void Report_says_set_for_the_clearance_and_never_holds_the_cookie()
    {
        var text = DiagnosticsReport.Build(
            Input(logLines: ["10:00 Cookie header: " + Cookie, "10:01 cf_clearance was Zx81secretvalue_9"]),
            Home
        );

        Assert.Contains("ModDB browser clearance: set", text);
        Assert.DoesNotContain("Zx81secretvalue_9", text);
        Assert.Contains("10:00 Cookie header: [redacted]", text);
        Assert.Contains("10:01 cf_clearance was [redacted]", text);
    }

    [Fact]
    public void Report_without_a_profile_says_so() =>
        Assert.Contains("Active profile: none", DiagnosticsReport.Build(Input(hasClearance: false), Home));

    [Fact]
    public void Report_keeps_only_the_last_200_log_lines()
    {
        var lines = Enumerable.Range(1, 250).Select(i => $"line {i}").ToList();

        var text = DiagnosticsReport.Build(Input(logLines: lines), Home);

        Assert.Contains("Last 200 log lines:", text);
        Assert.DoesNotContain("line 50\n", text.Replace("\r\n", "\n"));
        Assert.Contains("line 51", text);
        Assert.Contains("line 250", text);
    }

    [Theory]
    [InlineData("NAME=\"SteamOS\"\nPRETTY_NAME=\"SteamOS\"\n", "SteamOS")]
    [InlineData("PRETTY_NAME=\"Debian GNU/Linux 13 (trixie)\"", "Debian GNU/Linux 13 (trixie)")]
    [InlineData("PRETTY_NAME='Arch Linux'", "Arch Linux")]
    [InlineData("PRETTY_NAME=Fedora", "Fedora")]
    [InlineData("NAME=Fedora", null)]
    [InlineData("PRETTY_NAME=\"\"", null)]
    public void Os_name_comes_from_os_release(string osRelease, string? name) =>
        Assert.Equal(name, DiagnosticsReport.ParseOsRelease(osRelease));

    [Theory]
    [InlineData("/home/stalker", "~")]
    [InlineData("/home/stalker/Games", "~/Games")]
    [InlineData("/home/stalkerx/Games", "/home/stalkerx/Games")]
    [InlineData("/mnt/games", "/mnt/games")]
    public void Home_folder_shows_as_a_tilde(string path, string shown) =>
        Assert.Equal(shown, DisplayPath.Tilde(path, Home + "/"));

    [Fact]
    public async Task Log_tail_reads_the_last_lines_of_a_file_the_app_still_writes()
    {
        using var dir = new TempDir();
        var path = dir.WriteFile("gui.log", string.Join('\n', Enumerable.Range(1, 300).Select(i => $"l{i}")));
        await using var writer = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);

        var tail = await DiagnosticsReport.ReadLogTailAsync(path);

        Assert.Equal(200, tail.Count);
        Assert.Equal("l101", tail[0]);
        Assert.Equal("l300", tail[^1]);
    }

    [Fact]
    public void Secrets_are_the_whole_value_and_each_long_cookie_value_longest_first() =>
        Assert.Equal(
            ["cf_clearance=abcdefgh123; __cf_bm=zyxwvuts; v=1", "abcdefgh123", "zyxwvuts"],
            DiagnosticsReport.SecretsOf(" cf_clearance=abcdefgh123; __cf_bm=zyxwvuts; v=1 ", null, "  ")
        );

    [Fact]
    public async Task Log_tail_of_a_missing_file_is_empty() =>
        Assert.Empty(await DiagnosticsReport.ReadLogTailAsync("/nonexistent/gui.log"));
}
