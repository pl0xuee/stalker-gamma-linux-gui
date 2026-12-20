using Microsoft.Extensions.DependencyInjection;
using Stalker.Gamma.GammaInstallerServices;
using Stalker.Gamma.Models;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Mods;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Tests.Mods;

public sealed class Mo2ProfilesViewModelTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ServiceProvider _sp = new ServiceCollection().AddGuiHttpClient().BuildServiceProvider();
    private readonly FakeDialogs _dialogs = new();
    private readonly SettingsService _settings;
    private readonly Mo2Guard _guard;
    private readonly Mo2ProfilesViewModel _vm;
    private readonly CliProfile _profile;
    private bool _mo2Running;

    public Mo2ProfilesViewModelTests()
    {
        var log = new LogService(_dir.Join("gui.log"));
        var gui = new GuiSettingsService(log, _dir.Join("gui-settings.json"));
        _settings = new SettingsService(new StalkerGammaSettings(), gui, log, _dir.Join("settings.json"), _ => null);
        _profile = _settings.CreateDefaultProfile(_dir.Join("games"), makeActive: true);
        _guard = new Mo2Guard(() => _mo2Running);
        _vm = new Mo2ProfilesViewModel(
            _settings,
            new Mo2ProfileService(_sp.GetRequiredService<IHttpClientFactory>(), log),
            _guard,
            new NavigationService(),
            log,
            _dialogs,
            new OperationRunner(_sp, _settings, log, new ReadyUtilities(), new GammaProgress())
        );
        foreach (var name in new[] { "G.A.M.M.A", "Ironman", "Spare" })
        {
            Write($"profiles/{name}/modlist.txt", "+A\n-B\n+1- Audio_separator\n");
        }
        Write("ModOrganizer.ini", "[General]\r\nselected_profile=@ByteArray(Ironman)\r\n");
        _vm.Refresh();
    }

    private sealed class ReadyUtilities : IUtilitiesReady
    {
        public (bool IsReady, string Reason) Check() => (true, "");
    }

    public void Dispose()
    {
        _sp.Dispose();
        _dir.Dispose();
    }

    private void Write(string relative, string text)
    {
        var path = Path.Join(_profile.Gamma, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string ProfileDir(string name) => Path.Join(_profile.Gamma, "profiles", name);

    private Mo2ProfileRow Select(string name) => _vm.SelectedProfile = _vm.Profiles.Single(r => r.Name == name);

    private string Ini() => File.ReadAllText(Path.Join(_profile.Gamma, "ModOrganizer.ini"));

    [Fact]
    public void Rows_MarkInUseAndGammaProfiles()
    {
        Assert.Equal(["G.A.M.M.A", "Ironman", "Spare"], _vm.Profiles.Select(r => r.Name));
        Assert.Equal([false, true, false], _vm.Profiles.Select(r => r.IsInUse));
        Assert.Equal([true, false, false], _vm.Profiles.Select(r => r.IsGammaTarget));
        Assert.Equal("1 of 2 on", _vm.Profiles[0].ModsCaption);
        Assert.Equal("Mod Organizer opens Ironman", _vm.InUseSummary);
        Assert.Equal("GAMMA updates install into G.A.M.M.A", _vm.GammaTargetSummary);
    }

    [Theory]
    [InlineData("Ironman", Mo2ProfileFolders.InUseReason)]
    [InlineData("G.A.M.M.A", Mo2ProfileFolders.GammaTargetReason)]
    public void Delete_IsBlockedForInUseAndGammaProfiles(string name, string reason)
    {
        Select(name);

        Assert.False(_vm.DeleteSelectedCommand.CanExecute(null));
        Assert.Equal(reason, _vm.DeleteTip);
    }

    [Fact]
    public async Task Delete_RemovesAnUnusedProfile()
    {
        Select("Spare");

        await _vm.DeleteSelectedCommand.ExecuteAsync(null);

        Assert.False(Directory.Exists(ProfileDir("Spare")));
        Assert.Equal(["G.A.M.M.A", "Ironman"], _vm.Profiles.Select(r => r.Name));
        Assert.Equal("Deleted Spare", _vm.NoticeTitle);
    }

    [Fact]
    public async Task Delete_OfALinkedProfile_RemovesOnlyTheLink()
    {
        var target = _dir.Join("elsewhere", "Spare");
        Directory.CreateDirectory(_dir.Join("elsewhere"));
        Directory.Move(ProfileDir("Spare"), target);
        Directory.CreateSymbolicLink(ProfileDir("Spare"), target);
        _vm.Refresh();
        Select("Spare");

        await _vm.DeleteSelectedCommand.ExecuteAsync(null);

        Assert.False(Path.Exists(ProfileDir("Spare")));
        Assert.True(File.Exists(Path.Join(target, "modlist.txt")));
        Assert.Equal("Deleted Spare", _vm.NoticeTitle);
    }

    [Fact]
    public async Task Delete_RechecksAfterTheDialog()
    {
        Select("Spare");
        // Mod Organizer switched to Spare while the confirmation was open.
        Write("ModOrganizer.ini", "[General]\r\nselected_profile=@ByteArray(Spare)\r\n");

        await _vm.DeleteSelectedCommand.ExecuteAsync(null);

        Assert.True(Directory.Exists(ProfileDir("Spare")));
        Assert.Equal("Not deleted", _vm.NoticeTitle);
    }

    [Fact]
    public void WhileMo2IsOpen_NothingCanBeChanged()
    {
        Select("Spare");
        _mo2Running = true;
        _guard.NotifyChanged();

        Assert.True(_vm.IsMo2Running);
        Assert.False(_vm.DeleteSelectedCommand.CanExecute(null));
        Assert.False(_vm.UseInMo2Command.CanExecute(null));
        Assert.False(_vm.StartDuplicateCommand.CanExecute(null));
    }

    [Fact]
    public async Task UseInMo2_OnlyMo2_LeavesUpdatesWhereTheyWere()
    {
        Select("Spare");
        _dialogs.ChooseResult = 1;

        await _vm.UseInMo2Command.ExecuteAsync(null);

        Assert.Contains("selected_profile=@ByteArray(Spare)", Ini());
        Assert.Equal("G.A.M.M.A", _profile.Mo2Profile);
        Assert.True(_vm.Profiles.Single(r => r.Name == "Spare").IsInUse);
    }

    [Fact]
    public async Task UseInMo2_WithUpdates_SavesTheNewTarget()
    {
        Select("Spare");
        _dialogs.ChooseResult = 0;

        await _vm.UseInMo2Command.ExecuteAsync(null);

        Assert.Contains("selected_profile=@ByteArray(Spare)", Ini());
        Assert.Equal("Spare", _settings.ActiveProfile?.Mo2Profile);
        Assert.Contains("\"Mo2Profile\": \"Spare\"", File.ReadAllText(_dir.Join("settings.json")));
    }

    [Fact]
    public async Task UseInMo2_ClosingTheQuestion_ChangesNothing()
    {
        Select("Spare");
        _dialogs.ChooseResult = null;

        await _vm.UseInMo2Command.ExecuteAsync(null);

        Assert.Contains("selected_profile=@ByteArray(Ironman)", Ini());
    }

    [Fact]
    public void UseInMo2_IsOffForTheProfileAlreadyInUse()
    {
        Select("Ironman");

        Assert.False(_vm.UseInMo2Command.CanExecute(null));
    }

    [Fact]
    public async Task Duplicate_SuggestsAFreeNameAndCopies()
    {
        Select("Spare");

        _vm.StartDuplicateCommand.Execute(null);
        Assert.Equal("Spare copy", _vm.NewProfileName);
        await _vm.CreateDuplicateCommand.ExecuteAsync(null);

        Assert.Equal("+A\n-B\n+1- Audio_separator\n", File.ReadAllText(Path.Join(ProfileDir("Spare copy"), "modlist.txt")));
        Assert.Equal("Spare copy", _vm.SelectedProfile?.Name);
        Assert.False(_vm.IsDuplicating);
    }

    [Fact]
    public void Duplicate_RejectsATakenName()
    {
        Select("Spare");
        _vm.StartDuplicateCommand.Execute(null);

        _vm.NewProfileName = "ironman";

        Assert.Equal("A profile with that name already exists.", _vm.NewProfileNameError);
        Assert.False(_vm.CreateDuplicateCommand.CanExecute(null));
    }

    [Fact]
    public void WithoutGamma_ShowsTheEmptyState()
    {
        Directory.Delete(Path.Join(_profile.Gamma, "profiles"), true);

        _vm.Refresh();

        Assert.True(_vm.ShowEmptyState);
        Assert.Null(_vm.InUseSummary);
        Assert.Null(_vm.GammaTargetSummary);
    }
}
