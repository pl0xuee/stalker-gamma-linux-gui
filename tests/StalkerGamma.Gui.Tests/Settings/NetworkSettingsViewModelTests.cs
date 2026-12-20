using System.Runtime.Versioning;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Tests.Settings;

public sealed class NetworkSettingsViewModelTests : IDisposable
{
    private const string Firefox = "Mozilla/5.0 (X11; Linux x86_64; rv:135.0) Gecko/20100101 Firefox/135.0";
    private const string Secret = "s3cr3tClearanceValue";

    private readonly TempDir _dir = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly Dictionary<string, string?> _env = [];
    private readonly LogService _log;
    private readonly GuiSettingsService _gui;

    public NetworkSettingsViewModelTests()
    {
        _log = new LogService(_dir.Join("gui.log"));
        _gui = new GuiSettingsService(_log, _dir.Join("gui-settings.json"));
    }

    public void Dispose() => _dir.Dispose();

    private NetworkSettingsViewModel Create() => new(_gui, _log, _dialogs, name => _env.GetValueOrDefault(name));

    private GuiSettingsService Reread() => new(_log, _gui.FilePath);

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task SaveClearance_KeepsItPrivate_AndNeverLogsIt()
    {
        var vm = Create();
        vm.Cookie = $"  cf_clearance={Secret}  ";
        vm.UserAgent = Firefox;

        await vm.SaveClearanceCommand.ExecuteAsync(null);

        Assert.Null(vm.ClearanceError);
        Assert.True(vm.HasSavedClearance);
        Assert.Equal("Saved. ModDB downloads use your browser's clearance.", vm.ClearanceStatus);
        Assert.Equal($"cf_clearance={Secret}", Reread().Current.ModDbCookie);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(_gui.FilePath));
        Assert.DoesNotContain(Secret, File.ReadAllText(_dir.Join("gui.log")));
    }

    [Fact]
    public async Task SaveClearance_WithANonBrowserUserAgent_SaysWhy()
    {
        var vm = Create();
        vm.Cookie = Secret;
        vm.UserAgent = "curl/8.5.0";

        await vm.SaveClearanceCommand.ExecuteAsync(null);

        Assert.StartsWith("That doesn't look like a browser's User-Agent.", vm.ClearanceError);
        Assert.False(vm.HasSavedClearance);
        Assert.False(File.Exists(_gui.FilePath));
    }

    [Fact]
    public async Task SaveClearance_IsOffWhileNothingChanged()
    {
        var vm = Create();
        Assert.False(vm.SaveClearanceCommand.CanExecute(null));

        vm.Cookie = Secret;
        vm.UserAgent = Firefox;
        Assert.True(vm.SaveClearanceCommand.CanExecute(null));

        await vm.SaveClearanceCommand.ExecuteAsync(null);
        Assert.False(vm.SaveClearanceCommand.CanExecute(null));
    }

    [Fact]
    public async Task Clearance_And_Server_AreExclusive()
    {
        var vm = Create();
        vm.ServerUrl = "http://localhost:5000";
        await vm.SaveServerCommand.ExecuteAsync(null);

        vm.Cookie = Secret;
        vm.UserAgent = Firefox;
        await vm.SaveClearanceCommand.ExecuteAsync(null);

        Assert.StartsWith("Clear the workaround server above first.", vm.ClearanceError);
        Assert.Null(_gui.Current.ModDbCookie);

        await vm.ClearServerCommand.ExecuteAsync(null);
        await vm.SaveClearanceCommand.ExecuteAsync(null);
        vm.ServerUrl = "http://localhost:5000";
        await vm.SaveServerCommand.ExecuteAsync(null);

        Assert.StartsWith("Forget the browser clearance below first.", vm.ServerError);
        Assert.Null(_gui.Current.StalkerGammaServerUrl);
    }

    [Fact]
    public async Task SaveServer_RejectsAnAddressWithoutAScheme()
    {
        var vm = Create();
        vm.ServerUrl = "localhost:5000";

        await vm.SaveServerCommand.ExecuteAsync(null);

        Assert.Equal("Enter the server's full address, like http://localhost:5000.", vm.ServerError);
        Assert.Null(_gui.Current.StalkerGammaServerUrl);
    }

    [Fact]
    public async Task Forget_RemovesTheClearanceFromDisk()
    {
        _gui.Current.ModDbCookie = Secret;
        _gui.Current.ModDbUserAgent = Firefox;
        await _gui.SaveAsync();
        var vm = Create();
        Assert.Equal(Secret, vm.Cookie);

        await vm.ForgetClearanceCommand.ExecuteAsync(null);

        Assert.Equal("", vm.Cookie);
        Assert.Equal("", vm.UserAgent);
        Assert.False(vm.HasSavedClearance);
        Assert.Null(Reread().Current.ModDbCookie);
        Assert.DoesNotContain(Secret, File.ReadAllText(_gui.FilePath));
    }

    [Fact]
    public void AClearanceFromTheEnvironment_IsMentioned()
    {
        _env[SettingsService.CookieEnvVar] = Secret;
        _env[SettingsService.UserAgentEnvVar] = Firefox;

        var vm = Create();

        Assert.Contains(SettingsService.CookieEnvVar, vm.EnvironmentNote);
        Assert.Equal("", vm.Cookie);
    }

    [Fact]
    public void Links_OpenModDbAndTheGuide()
    {
        var vm = Create();

        vm.OpenModDbCommand.Execute(null);
        vm.OpenWikiCommand.Execute(null);

        Assert.Equal(NetworkSettingsViewModel.ModDbUrl, _dialogs.Opened[0]);
        Assert.StartsWith("https://", _dialogs.Opened[1]);
        Assert.Null(vm.LinkError);
    }
}
