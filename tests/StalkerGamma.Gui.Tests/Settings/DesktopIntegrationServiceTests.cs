using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Desktop;

namespace StalkerGamma.Gui.Tests.Settings;

public sealed class DesktopIntegrationServiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly Dictionary<string, string?> _env = [];
    private int _refreshes;

    public void Dispose() => _dir.Dispose();

    private DesktopIntegrationService Create() =>
        new(
            new LogService(_dir.Join("logs", "gui.log")),
            name => _env.GetValueOrDefault(name),
            _dir.Join("data"),
            (_, _) =>
            {
                _refreshes++;
                return Task.CompletedTask;
            }
        );

    private static Dictionary<string, string> Keys(string entry) =>
        entry
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Select(line => line.Split('=', 2))
            .ToDictionary(kv => kv[0], kv => kv[1]);

    [Fact]
    public void Entry_points_at_the_AppImage_and_groups_the_window()
    {
        var keys = Keys(DesktopIntegrationService.BuildEntry("/home/me/Apps/StalkerGammaGui.AppImage"));

        Assert.Equal("Application", keys["Type"]);
        Assert.Equal("Stalker GAMMA GUI", keys["Name"]);
        Assert.Equal("\"/home/me/Apps/StalkerGammaGui.AppImage\" %U", keys["Exec"]);
        Assert.Equal("/home/me/Apps/StalkerGammaGui.AppImage", keys["TryExec"]);
        Assert.Equal("stalker-gamma-gui", keys["Icon"]);
        Assert.Equal("StalkerGamma.Gui", keys["StartupWMClass"]);
        Assert.Equal("Game;", keys["Categories"]);
        Assert.False(string.IsNullOrWhiteSpace(keys["Comment"]));
        Assert.EndsWith(";", keys["Keywords"]);
    }

    [Fact]
    public void Entry_starts_with_its_group_header() =>
        Assert.StartsWith("[Desktop Entry]\n", DesktopIntegrationService.BuildEntry("/a.AppImage"));

    [Theory]
    [InlineData("/home/me/My Games/gamma.AppImage", "\"/home/me/My Games/gamma.AppImage\" %U")]
    [InlineData("/home/me/100%/gamma.AppImage", "\"/home/me/100%%/gamma.AppImage\" %U")]
    [InlineData("/home/me/$HOME/a\"b.AppImage", "\"/home/me/\\\\$HOME/a\\\\\"b.AppImage\" %U")]
    [InlineData("/home/me/back\\slash.AppImage", "\"/home/me/back\\\\\\\\slash.AppImage\" %U")]
    [InlineData("/home/me/`tick`.AppImage", "\"/home/me/\\\\`tick\\\\`.AppImage\" %U")]
    public void Exec_quotes_odd_characters_in_the_path(string path, string exec) =>
        Assert.Equal(exec, Keys(DesktopIntegrationService.BuildEntry(path))["Exec"]);

    [Theory]
    [InlineData("/home/me/a\nb.AppImage")]
    [InlineData("/home/me/a\rb.AppImage")]
    public void A_line_break_in_the_path_is_refused(string path) =>
        Assert.Throws<ArgumentException>(() => DesktopIntegrationService.BuildEntry(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative/gamma.AppImage")]
    public void Without_an_AppImage_there_is_nothing_to_add(string? appImage)
    {
        _env["APPIMAGE"] = appImage;

        Assert.Equal(DesktopEntryState.Unavailable, Create().State);
    }

    [Fact]
    public async Task Install_writes_the_entry_and_icon_then_remove_takes_both_away()
    {
        _env["APPIMAGE"] = "/home/me/gamma.AppImage";
        _env["APPDIR"] = _dir.Path;
        _dir.WriteFile("stalker-gamma-gui.png", "png");
        var desktop = Create();
        Assert.Equal(DesktopEntryState.NotInstalled, desktop.State);

        await desktop.InstallAsync(CancellationToken.None);

        Assert.Equal(DesktopEntryState.Installed, desktop.State);
        Assert.Equal(_dir.Join("data", "applications", "stalker-gamma-gui.desktop"), desktop.EntryPath);
        Assert.Equal("png", File.ReadAllText(desktop.IconPath));
        Assert.Equal(1, _refreshes);

        await desktop.RemoveAsync(CancellationToken.None);

        Assert.Equal(DesktopEntryState.NotInstalled, desktop.State);
        Assert.False(File.Exists(desktop.IconPath));
        Assert.Equal(2, _refreshes);
    }

    [Fact]
    public async Task Install_without_an_icon_in_the_AppImage_still_adds_the_entry()
    {
        _env["APPIMAGE"] = "/home/me/gamma.AppImage";
        var desktop = Create();

        await desktop.InstallAsync(CancellationToken.None);

        Assert.Equal(DesktopEntryState.Installed, desktop.State);
        Assert.False(File.Exists(desktop.IconPath));
    }

    [Fact]
    public async Task Moving_the_AppImage_makes_the_entry_outdated()
    {
        _env["APPIMAGE"] = "/home/me/gamma.AppImage";
        var desktop = Create();
        await desktop.InstallAsync(CancellationToken.None);

        _env["APPIMAGE"] = "/home/me/Apps/gamma.AppImage";

        Assert.Equal(DesktopEntryState.Outdated, desktop.State);
    }

    [Fact]
    public async Task Install_outside_an_AppImage_is_refused() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => Create().InstallAsync(CancellationToken.None));

    [Theory]
    [InlineData(DesktopEntryState.NotInstalled, false, true)]
    [InlineData(DesktopEntryState.NotInstalled, true, false)]
    [InlineData(DesktopEntryState.Installed, false, false)]
    [InlineData(DesktopEntryState.Outdated, false, false)]
    [InlineData(DesktopEntryState.Unavailable, false, false)]
    public void Menu_entry_is_offered_once_and_only_when_missing(
        DesktopEntryState state,
        bool alreadyOffered,
        bool offered
    ) => Assert.Equal(offered, DesktopIntegrationOffer.ShouldOffer(state, alreadyOffered));
}
