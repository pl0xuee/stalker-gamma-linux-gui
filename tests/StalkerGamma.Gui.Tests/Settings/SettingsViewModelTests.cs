using System.Runtime.Versioning;
using System.Net.Http;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Stalker.Gamma.GammaInstallerServices;
using Stalker.Gamma.Models;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Desktop;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Tests.Settings;

public sealed class SettingsViewModelTests : IDisposable
{
    private sealed class ReadyUtilities : IUtilitiesReady
    {
        public (bool IsReady, string Reason) Check() => (true, "");
    }

    private readonly TempDir _dir = new();
    private readonly ServiceProvider _sp = new ServiceCollection().AddGuiHttpClient().BuildServiceProvider();
    private readonly FakeDialogs _dialogs = new();
    private readonly List<string> _logLines = [];
    private readonly LogService _log;
    private readonly GuiSettingsService _gui;
    private SettingsService _settings = null!;

    public SettingsViewModelTests()
    {
        _log = new LogService(_dir.Join("logs", "gui.log"));
        _log.LineAdded += _logLines.Add;
        _gui = new GuiSettingsService(_log, _dir.Join("config", "gui-settings.json"));
    }

    public void Dispose()
    {
        _sp.Dispose();
        _dir.Dispose();
    }

    private string SettingsFile => _dir.Join("config", "settings.json");

    private string Root(string name) => _dir.Join("games", name);

    private void Seed(params CliProfile[] profiles)
    {
        var settings = new CliSettings { Profiles = [.. profiles] };
        Directory.CreateDirectory(_dir.Join("config"));
        settings.Save(SettingsFile);
    }

    private CliProfile Profile(string name, bool active = false) =>
        new()
        {
            ProfileName = name,
            Active = active,
            Anomaly = Path.Join(Root(name), "anomaly"),
            Gamma = Path.Join(Root(name), "gamma"),
            Cache = Path.Join(Root(name), "cache"),
        };

    private SettingsViewModel Create()
    {
        _settings = new SettingsService(new StalkerGammaSettings(), _gui, _log, SettingsFile, _ => null);
        var factory = _sp.GetRequiredService<IHttpClientFactory>();
        var runner = new OperationRunner(_sp, _settings, _log, new ReadyUtilities(), new GammaProgress());
        var desktop = new DesktopIntegrationService(_log, _ => null, _dir.Join("data"), (_, _) => Task.CompletedTask);
        return new SettingsViewModel(
            _settings,
            _gui,
            new Mo2ProfileService(factory, _log),
            new DiskInfoService(),
            _log,
            _dialogs,
            runner,
            new AppUpdateService(factory),
            new UpdateStatusService(_gui, _log),
            desktop
        );
    }

    private CliSettings OnDisk() => CliSettings.Load(SettingsFile).Settings;

    [Fact]
    public void WithoutProfiles_ThereIsNothingToEditOrSave()
    {
        var vm = Create();

        Assert.False(vm.HasProfiles);
        Assert.True(vm.CanCreateFirstProfile);
        Assert.Null(vm.Editor);
        Assert.False(vm.IsDirty);
        Assert.False(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task CreateProfile_FromEmpty_SavesAnActiveProfileRightAway()
    {
        var vm = Create();

        await vm.NewProfileCommand.ExecuteAsync(null);

        Assert.True(vm.HasProfiles);
        Assert.NotNull(vm.Editor);
        Assert.False(vm.IsDirty);
        var saved = Assert.Single(OnDisk().Profiles);
        Assert.True(saved.Active);
        Assert.Equal(Path.Join(SettingsService.DefaultInstallRoot, "anomaly"), saved.Anomaly);
    }

    [Fact]
    public async Task NewProfile_NextToAnother_GetsItsOwnFolders()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();

        await vm.NewProfileCommand.ExecuteAsync(null);

        Assert.Equal(2, OnDisk().Profiles.Count);
        Assert.Same(vm.Profiles[1], vm.SelectedProfile);
        Assert.False(vm.Profiles[1].Active);
        Assert.NotEqual(vm.Profiles[0].Gamma, vm.Profiles[1].Gamma);
    }

    [Fact]
    public void Edits_StayInTheCopy_UntilSaved()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();
        var stored = vm.SelectedProfile!;

        vm.Editor!.DownloadThreads = 8;

        Assert.True(vm.IsDirty);
        Assert.Equal(2, stored.DownloadThreads);
        Assert.Equal(2, _settings.ActiveProfile!.DownloadThreads);
        Assert.Equal(2, OnDisk().Profiles[0].DownloadThreads);
    }

    [Fact]
    public void ChangingAFieldBack_IsNotAnUnsavedChange()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();

        vm.Editor!.ProfileName = "Other";
        vm.Editor.ProfileName = "Gamma";

        Assert.False(vm.IsDirty);
        Assert.False(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Save_WritesTheCopyAndClearsTheChanges()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();

        vm.Editor!.DownloadThreads = 8;
        vm.Editor.ProfileName = "  Main  ";
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsDirty);
        var saved = Assert.Single(OnDisk().Profiles);
        Assert.Equal(8, saved.DownloadThreads);
        Assert.Equal("Main", saved.ProfileName);
        Assert.True(saved.Active);
        Assert.Contains(_logLines, l => l.EndsWith("Saved profile Main"));
    }

    [Fact]
    public void Revert_RestoresTheSavedValues()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();
        var anomaly = vm.Editor!.Anomaly;

        vm.Folders[0].Text = "/elsewhere";
        vm.Editor.DownloadThreads = 9;
        vm.RevertCommand.Execute(null);

        Assert.False(vm.IsDirty);
        Assert.Equal(anomaly, vm.Editor.Anomaly);
        Assert.Equal(anomaly, vm.Folders[0].Text);
        Assert.Equal(2, vm.Editor.DownloadThreads);
    }

    [Fact]
    public void FolderField_WritesThroughToTheCopy()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();

        vm.Folders[1].Text = "/games/elsewhere";

        Assert.Equal("/games/elsewhere", vm.Editor!.Gamma);
        Assert.True(vm.IsDirty);
    }

    [Theory]
    [InlineData("")]
    [InlineData("games/GAMMA")]
    public void AFolderThatIsntAFullPath_BlocksSave(string path)
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();

        vm.Folders[0].Text = path;

        Assert.NotNull(vm.Folders[0].Error);
        Assert.Equal("Fix the marked fields to save.", vm.SaveBlockedReason);
        Assert.False(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void ADuplicateName_BlocksSave()
    {
        Seed(Profile("Gamma", active: true), Profile("Test"));
        var vm = Create();

        vm.Editor!.ProfileName = "Test ";

        Assert.Equal("Another profile is already called Test.", vm.NameError);
        Assert.False(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void AnMo2ProfileWithASlash_BlocksSave()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();

        vm.Editor!.Mo2Profile = "../G.A.M.M.A";

        Assert.NotNull(vm.Mo2ProfileError);
        Assert.False(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AFailedSave_ShowsWhy_AndKeepsTheEditsUnsaved()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();
        var stored = vm.SelectedProfile!;
        var config = _dir.Join("config");
        File.SetUnixFileMode(config, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            vm.Editor!.DownloadThreads = 8;
            await vm.SaveCommand.ExecuteAsync(null);
        }
        finally
        {
            File.SetUnixFileMode(config, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.NotNull(vm.Problem);
        Assert.Equal("Could not save settings", vm.Problem.Title);
        Assert.Contains("chown", vm.Problem.Command);
        Assert.Equal(2, stored.DownloadThreads);
        Assert.True(vm.IsDirty);
        Assert.Equal(2, OnDisk().Profiles[0].DownloadThreads);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AnUnreadableSettingsFile_IsReadOnly_AndOffersNoNewProfile()
    {
        Seed(Profile("Gamma", active: true));
        File.SetUnixFileMode(SettingsFile, UnixFileMode.None);
        try
        {
            var vm = Create();

            Assert.True(vm.IsReadOnly);
            Assert.False(vm.CanCreateFirstProfile);
            vm.Editor?.ProfileName = "Other";
            Assert.False(vm.SaveCommand.CanExecute(null));
        }
        finally
        {
            File.SetUnixFileMode(SettingsFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [AvaloniaFact]
    public void SwitchingProfiles_WithChanges_CancelKeepsTheEdits()
    {
        Seed(Profile("Gamma", active: true), Profile("Test"));
        var vm = Create();
        var first = vm.Profiles[0];
        vm.Editor!.DownloadThreads = 8;
        _dialogs.Choices.Enqueue(2);

        vm.SelectedProfile = vm.Profiles[1];
        Dispatcher.UIThread.RunJobs();

        Assert.Same(first, vm.SelectedProfile);
        Assert.Equal(8, vm.Editor!.DownloadThreads);
        Assert.True(vm.IsDirty);
        Assert.Contains("You changed Gamma without saving.", Assert.Single(_dialogs.Asked));
    }

    [Fact]
    public void SwitchingProfiles_WithChanges_DiscardLoadsTheOther()
    {
        Seed(Profile("Gamma", active: true), Profile("Test"));
        var vm = Create();
        vm.Editor!.DownloadThreads = 8;
        _dialogs.Choices.Enqueue(1);

        vm.SelectedProfile = vm.Profiles[1];

        Assert.Equal("Test", vm.Editor!.ProfileName);
        Assert.False(vm.IsDirty);
        Assert.Equal(2, vm.Profiles[0].DownloadThreads);
    }

    [Fact]
    public async Task SwitchingProfiles_WithChanges_SaveWritesThemFirst()
    {
        Seed(Profile("Gamma", active: true), Profile("Test"));
        var vm = Create();
        vm.Editor!.DownloadThreads = 8;
        _dialogs.Choices.Enqueue(0);

        vm.SelectedProfile = vm.Profiles[1];
        for (var i = 0; i < 100 && vm.Editor!.ProfileName != "Test"; i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.Equal("Test", vm.Editor!.ProfileName);
        Assert.Equal(8, OnDisk().Profiles[0].DownloadThreads);
    }

    [Fact]
    public void SwitchingProfiles_WithoutChanges_DoesNotAsk()
    {
        Seed(Profile("Gamma", active: true), Profile("Test"));
        var vm = Create();

        vm.SelectedProfile = vm.Profiles[1];

        Assert.Empty(_dialogs.Asked);
        Assert.Equal("Test", vm.Editor!.ProfileName);
        Assert.True(vm.CanMakeActive);
        Assert.False(vm.IsSelectedActive);
    }

    [Fact]
    public async Task LeavingThePage_WithChanges_CanBeCancelled()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();
        vm.Editor!.DownloadThreads = 8;
        _dialogs.Choices.Enqueue(null);

        Assert.False(await vm.ConfirmLeaveAsync());
        Assert.True(vm.IsDirty);
    }

    [Fact]
    public async Task LeavingThePage_Discard_DropsTheChanges()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();
        vm.Editor!.DownloadThreads = 8;
        _dialogs.Choices.Enqueue(1);

        Assert.True(await vm.ConfirmLeaveAsync());
        Assert.False(vm.IsDirty);
        Assert.Equal(2, vm.Editor.DownloadThreads);
    }

    [Fact]
    public async Task LeavingThePage_WithChangesThatCantBeSaved_OnlyOffersDiscard()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();
        vm.Folders[0].Text = "relative";
        _dialogs.Choices.Enqueue(0);

        Assert.True(await vm.ConfirmLeaveAsync());
        Assert.Contains("[Discard|Cancel]", Assert.Single(_dialogs.Asked));
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public async Task Reload_KeepsUnsavedEdits()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();
        vm.Editor!.DownloadThreads = 8;

        await vm.OnNavigatedToAsync(null);

        Assert.True(vm.IsDirty);
        Assert.Equal(8, vm.Editor!.DownloadThreads);
    }

    [Fact]
    public async Task DeletingTheActiveProfile_MakesTheNextOneActive()
    {
        Seed(Profile("Gamma", active: true), Profile("Test"));
        var vm = Create();

        await vm.DeleteProfileCommand.ExecuteAsync(null);

        var left = Assert.Single(OnDisk().Profiles);
        Assert.Equal("Test", left.ProfileName);
        Assert.True(left.Active);
        Assert.Equal("Test", vm.Editor!.ProfileName);
        Assert.Contains("Its Anomaly, GAMMA and cache folders stay on disk.", Assert.Single(_dialogs.Asked));
    }

    [Fact]
    public async Task DeletingTheLastProfile_ShowsTheEmptyState()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();

        await vm.DeleteProfileCommand.ExecuteAsync(null);

        Assert.False(vm.HasProfiles);
        Assert.Null(vm.Editor);
        Assert.Empty(OnDisk().Profiles);
    }

    [Fact]
    public async Task Delete_NotConfirmed_KeepsTheProfile()
    {
        Seed(Profile("Gamma", active: true));
        var vm = Create();
        _dialogs.ConfirmAnswer = false;

        await vm.DeleteProfileCommand.ExecuteAsync(null);

        Assert.Single(OnDisk().Profiles);
        Assert.True(vm.HasProfiles);
    }

    [Fact]
    public async Task MakeActive_BeforeGammaIsInstalled_JustSwitchesTheProfile()
    {
        Seed(Profile("Gamma", active: true), Profile("Test"));
        var vm = Create();
        vm.SelectedProfile = vm.Profiles[1];

        await vm.MakeActiveCommand.ExecuteAsync(null);

        Assert.True(vm.IsSelectedActive);
        Assert.False(vm.IsDirty);
        Assert.Equal(["Test"], OnDisk().Profiles.Where(p => p.Active).Select(p => p.ProfileName));
    }

    [Fact]
    public async Task MakeActive_WithAMissingProfilesFolder_SaysWhatToDo()
    {
        Seed(Profile("Gamma", active: true), Profile("Test"));
        _dir.WriteFile(Path.Join("games", "Test", "gamma", "ModOrganizer.ini"), "[General]\n");
        var vm = Create();
        vm.SelectedProfile = vm.Profiles[1];

        await vm.MakeActiveCommand.ExecuteAsync(null);

        Assert.Equal("Could not make Test active", vm.Problem?.Title);
        Assert.False(vm.IsSelectedActive);
        Assert.Equal(["Gamma"], OnDisk().Profiles.Where(p => p.Active).Select(p => p.ProfileName));
    }

    [Fact]
    public void NextInstallRoot_SkipsRootsInUse()
    {
        CliProfile[] profiles = [new() { Anomaly = "/g/GAMMA/anomaly", Gamma = "/g/GAMMA/gamma", Cache = "/g/GAMMA/cache" }];

        Assert.Equal("/g/GAMMA-2", SettingsViewModel.NextInstallRoot("/g/GAMMA", profiles));
        Assert.Equal("/g/GAMMA", SettingsViewModel.NextInstallRoot("/g/GAMMA", []));
        Assert.Equal(
            "/g/GAMMA",
            SettingsViewModel.NextInstallRoot("/g/GAMMA", [new() { Anomaly = "/g/GAMMA-old/anomaly", Gamma = "/x", Cache = "/y" }])
        );
    }

    [Fact]
    public void SaveErrors_SayWhatToDo()
    {
        const string path = "/home/u/.config/stalker-gamma/settings.json";

        var readOnly = SettingsViewModel.DescribeSaveError(new SettingsReadOnlyException(path), path);
        var denied = SettingsViewModel.DescribeSaveError(new UnauthorizedAccessException("Access denied"), path);
        var full = SettingsViewModel.DescribeSaveError(new IOException("No space left on device"), path);
        var other = SettingsViewModel.DescribeSaveError(new IOException("Input/output error"), path);

        Assert.All([readOnly, denied, full, other], p => Assert.Equal("Could not save settings", p.Title));
        Assert.True(readOnly.HasCommand);
        Assert.StartsWith("sudo chown -R \"$USER\":", denied.Command);
        Assert.Contains("is full", full.Message);
        Assert.False(full.HasCommand);
        Assert.Equal("Input/output error. Press Save to try again.", other.Message);
    }

    [Fact]
    public void ActivateErrors_SayWhatToDo()
    {
        var target = new CliProfile { ProfileName = "Test", Mo2Profile = "G.A.M.M.A" };

        Assert.Contains(
            "couldn't be downloaded",
            SettingsViewModel.DescribeActivateError(new HttpRequestException("offline"), target).Message
        );
        Assert.Contains(
            "Repair GAMMA",
            SettingsViewModel.DescribeActivateError(new DirectoryNotFoundException("profiles"), target).Message
        );
    }

    [Fact]
    public async Task NetworkSettings_WorkWithoutAProfile()
    {
        var vm = Create();

        vm.Network.ServerUrl = "http://localhost:5000";
        await vm.Network.SaveServerCommand.ExecuteAsync(null);

        Assert.False(vm.HasProfiles);
        Assert.Equal("http://localhost:5000", _gui.Current.StalkerGammaServerUrl);
        Assert.NotNull(vm.Network.ServerStatus);
        Assert.False(File.Exists(SettingsFile));
    }

    [Fact]
    public async Task ApplicationToggles_SaveRightAway()
    {
        var vm = Create();

        vm.Application.CheckUpdatesOnStartup = false;
        for (var i = 0; i < 100 && !File.Exists(_gui.FilePath); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        var reread = new GuiSettingsService(_log, _gui.FilePath);
        Assert.False(reread.Current.CheckUpdatesOnStartup);
        Assert.True(reread.Current.NotifyOnFinish);
    }

    [Fact]
    public void AppUpdate_FoundInTheBackground_IsOfferedWithoutCheckingAgain()
    {
        _gui.Current.AvailableAppVersion = "999.0.0";
        _gui.Current.AvailableAppReleaseUrl = "https://example.invalid/release";
        _gui.Current.AvailableAppAssetUrl = "https://example.invalid/app";
        _gui.Current.AvailableAppAssetSha256 = "abc";

        var vm = Create();

        Assert.Equal(AppUpdateState.Available, vm.Application.UpdateState);
        Assert.True(vm.Application.HasReleasePage);
        Assert.StartsWith("Version 999.0.0 is available.", vm.Application.UpdateText);
    }

    [Fact]
    public async Task CopyDiagnostics_NeverIncludesTheCookie()
    {
        const string cookie = "cf_clearance=s3cr3tClearanceValue; __cf_bm=an0therSecret";
        _gui.Current.ModDbCookie = cookie;
        _gui.Current.ModDbUserAgent = "Mozilla/5.0 (X11; Linux x86_64; rv:135.0) Gecko/20100101 Firefox/135.0";
        _log.Append($"leaked {cookie}");
        var vm = Create();

        await vm.Application.CopyDiagnosticsCommand.ExecuteAsync(null);

        var text = Assert.Single(_dialogs.Copied);
        Assert.DoesNotContain("s3cr3tClearanceValue", text);
        Assert.DoesNotContain("an0therSecret", text);
        Assert.Equal("Copied. Paste it into your bug report.", vm.Application.ActionText);
    }

    [Fact]
    public async Task CopyDiagnostics_WithoutAClipboard_SaysSo()
    {
        var vm = Create();
        _dialogs.HasClipboard = false;

        await vm.Application.CopyDiagnosticsCommand.ExecuteAsync(null);

        Assert.True(vm.Application.ActionFailed);
        Assert.Equal("There's no clipboard to copy to.", vm.Application.ActionText);
    }

    [Fact]
    public void OpenLog_BeforeAnythingWasLogged_SaysWhy()
    {
        var vm = Create();

        vm.Application.OpenLogCommand.Execute(null);

        Assert.True(vm.Application.ActionFailed);
        Assert.EndsWith("does not exist yet.", vm.Application.ActionText);
    }
}
