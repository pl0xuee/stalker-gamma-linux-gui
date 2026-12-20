using System.Runtime.Versioning;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class GuiSettingsServiceTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string SettingsFile => _dir.Join("gui-settings.json");

    private GuiSettingsService Create() => new(new LogService(_dir.Join("logs", "gui.log")), SettingsFile);

    [Fact]
    public void MissingFile_GivesDefaults()
    {
        var gui = Create().Current;

        Assert.True(gui.CheckUpdatesOnStartup);
        Assert.True(gui.NotifyOnFinish);
        Assert.Equal(240, gui.LogPaneHeight);
        Assert.Equal(10, gui.BackupKeep);
        Assert.True(gui.BackupBeforeUpdate);
        Assert.Null(gui.UltrawideCardExpanded);
        Assert.Empty(gui.Steam);
    }

    [Fact]
    public async Task Save_RoundTripsEveryKindOfValue()
    {
        var service = Create();
        service.Current.ModDbCookie = "cf_clearance=abc";
        service.Current.Window.Width = 1200;
        service.Current.LastInstallOptions = new InstallRunOptions(
            true, false, true, true, true, false, false, true, null, null, false, 4
        );
        service.Current.LastUpdateOptions = new UpdateRunOptions(true, true, false, true, null, Minimal: true);
        service.Current.Steam["/games/gamma"] = new SteamProfileChoice
        {
            LaunchMode = SteamLaunchMode.StraightIn,
            DxVariant = DxVariant.Dx11,
            MangoHud = true,
            ExtraComponents = false,
        };
        await service.SaveAsync();

        var reloaded = Create().Current;

        Assert.Equal("cf_clearance=abc", reloaded.ModDbCookie);
        Assert.Equal(1200, reloaded.Window.Width);
        Assert.Equal(service.Current.LastInstallOptions, reloaded.LastInstallOptions);
        Assert.Equal(service.Current.LastUpdateOptions, reloaded.LastUpdateOptions);
        Assert.Equal(service.Current.Steam["/games/gamma"], reloaded.Steam["/games/gamma"]);
        Assert.Contains("\"StraightIn\"", File.ReadAllText(SettingsFile));
    }

    [Fact]
    public void SteamChoiceSavedBeforeExtraComponents_KeepsThemOn()
    {
        File.WriteAllText(SettingsFile, """{ "Steam": { "/games/gamma": { "GameMode": true } } }""");

        var choice = Create().Current.Steam["/games/gamma"];

        Assert.True(choice.GameMode);
        Assert.True(choice.ExtraComponents);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Save_WritesAPrivateFile()
    {
        var service = Create();

        await service.SaveAsync();

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(SettingsFile));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Save_TightensAnExistingLooseFile()
    {
        _dir.WriteFile("gui-settings.json", "{}");
        File.SetUnixFileMode(SettingsFile, (UnixFileMode)0b110_100_100);

        await Create().SaveAsync();

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(SettingsFile));
    }

    [Fact]
    public async Task Save_RaisesChanged()
    {
        var service = Create();
        var raised = 0;
        service.Changed += () => raised++;

        await service.SaveAsync();

        Assert.Equal(1, raised);
    }

    [Fact]
    public void CorruptFile_IsBackedUpAndDefaultsAreUsed()
    {
        _dir.WriteFile("gui-settings.json", "{ broken");

        var gui = Create().Current;

        Assert.True(gui.CheckUpdatesOnStartup);
        Assert.Single(Directory.GetFiles(_dir.Path, "gui-settings.json.corrupt-*"));
    }

    [Fact]
    public void NullCollections_AreReplacedWithEmptyOnes()
    {
        _dir.WriteFile("gui-settings.json", """{ "Steam": null, "Window": null }""");

        var gui = Create().Current;

        Assert.NotNull(gui.Window);
        Assert.Empty(gui.Steam);
    }

    [Fact]
    public async Task UnknownKeys_SurviveASave()
    {
        _dir.WriteFile("gui-settings.json", """{ "FutureFlag": 3 }""");
        var service = Create();

        await service.SaveAsync();

        Assert.Contains("\"FutureFlag\": 3", File.ReadAllText(SettingsFile));
    }

    [Fact]
    public void Migration_MovesTheServerUrlOutOfCliSettings()
    {
        var service = Create();
        var cli = new CliSettings { StalkerGammaServerUrl = " http://server:8080 " };

        Assert.True(service.MigrateFromCliSettings(cli));

        Assert.Null(cli.StalkerGammaServerUrl);
        Assert.Equal("http://server:8080", service.Current.StalkerGammaServerUrl);
        Assert.Equal("http://server:8080", Create().Current.StalkerGammaServerUrl);
    }

    [Fact]
    public void Migration_KeepsAnExistingGuiValue()
    {
        var service = Create();
        service.Current.StalkerGammaServerUrl = "http://newer";
        var cli = new CliSettings { StalkerGammaServerUrl = "http://older" };

        Assert.True(service.MigrateFromCliSettings(cli));

        Assert.Null(cli.StalkerGammaServerUrl);
        Assert.Equal("http://newer", service.Current.StalkerGammaServerUrl);
    }

    [Fact]
    public void Migration_DoesNothingWithoutALegacyValue()
    {
        Assert.False(Create().MigrateFromCliSettings(new CliSettings()));
        Assert.False(File.Exists(SettingsFile));
    }
}
