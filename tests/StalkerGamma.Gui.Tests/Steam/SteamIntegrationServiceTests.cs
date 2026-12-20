using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Steam;

public sealed class SteamIntegrationServiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly SteamInstallation _steam;
    private readonly ShortcutsVdfService _shortcuts = new();
    private readonly ConfigVdfService _config = new();
    private readonly SteamIntegrationService _service;
    private readonly CompatTool _ge;

    public SteamIntegrationServiceTests()
    {
        _steam = new SteamInstallation(_dir.Join("Steam"), "12345678");
        _dir.WriteFile(
            "Steam/config/config.vdf",
            "\"InstallConfigStore\"\n{\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t}\n\t\t}\n\t}\n}\n"
        );
        _ge = new CompatTool("GE-Proton10-4", "GE-Proton10-4", _dir.Join("Steam", "compatibilitytools.d", "GE-Proton10-4"));
        var log = new LogService(_dir.Join("gui.log"));
        _service = new SteamIntegrationService(
            _shortcuts,
            _config,
            new SteamProcessService(log),
            new ProtonPrefixService(log),
            new ProtontricksService(log),
            new SteamGridArtService(log),
            new GuiSettingsService(log, _dir.Join("gui-settings.json")),
            log
        );
    }

    public void Dispose() => _dir.Dispose();

    private SteamSetupContext Context(string launchOptions = "%command%", CompatTool? tool = null) =>
        new(_steam, tool ?? _ge, "STALKER GAMMA", _dir.Join("GAMMA", "ModOrganizer.exe"), launchOptions);

    private void WriteSetup(SteamSetupContext ctx)
    {
        var shortcut = _shortcuts.Upsert(ctx.Steam, ctx.AppName, ctx.Mo2Exe, ctx.StartDir, ctx.LaunchOptions);
        _config.SetCompatTool(ctx.Steam, shortcut.UnsignedAppId, ctx.Tool.InternalName);
    }

    [Fact]
    public void FindUpToDate_NothingWritten_IsNull()
    {
        Assert.Null(_service.FindUpToDate(Context()));
    }

    [Fact]
    public void FindUpToDate_SameSetup_IsTheShortcut()
    {
        WriteSetup(Context());

        var entry = _service.FindUpToDate(Context());

        Assert.NotNull(entry);
        Assert.Equal("STALKER GAMMA", entry.AppName);
    }

    [Fact]
    public void FindUpToDate_OtherLaunchOptions_IsNull()
    {
        WriteSetup(Context());

        Assert.Null(_service.FindUpToDate(Context("PROTON_LOG=1 %command%")));
    }

    [Fact]
    public void FindUpToDate_OtherProton_IsNull()
    {
        WriteSetup(Context());
        var valve = new CompatTool("proton_9", "Proton 9.0", _dir.Join("Steam", "steamapps", "common", "Proton 9.0"), IsValve: true);

        Assert.Null(_service.FindUpToDate(Context(tool: valve)));
    }

    [Fact]
    public void FindUpToDate_DamagedShortcuts_IsNull()
    {
        _dir.WriteFile(Path.GetRelativePath(_dir.Path, _steam.ShortcutsVdfPath), "\0shortcuts\0\0");

        Assert.Null(_service.FindUpToDate(Context()));
    }

    [Fact]
    public void GammaKey_IgnoresTheTrailingSlash()
    {
        Assert.Equal(SteamIntegrationService.GammaKey("/games/GAMMA/"), SteamIntegrationService.GammaKey("/games/GAMMA"));
    }

    [Fact]
    public void Context_StartsInTheModOrganizerFolder()
    {
        var ctx = Context();

        Assert.Equal(_dir.Join("GAMMA"), ctx.StartDir);
        Assert.Equal(ProtontricksService.Components(extras: true), ctx.Components);
    }
}
