using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Mods;
using StalkerGamma.Gui.ViewModels;
using Stalker.Gamma.Models;

namespace StalkerGamma.Gui.Tests.Mods;

public sealed class ModsViewModelTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ServiceProvider _sp = new ServiceCollection().AddGuiHttpClient().BuildServiceProvider();
    private readonly FakeDialogs _dialogs = new();
    private readonly SettingsService _settings;
    private readonly Mo2Guard _guard;
    private readonly ModsViewModel _vm;
    private readonly CliProfile _profile;
    private bool _mo2Running;

    // File order: highest priority first, a separator after its members.
    private const string List = "# header\n+Sky\n-Radio\n+1- Audio_separator\n+Shaders\n+\n   \n+2- Visual_separator\n*Unmanaged: DLC\n";

    public ModsViewModelTests()
    {
        var log = new LogService(_dir.Join("gui.log"));
        var gui = new GuiSettingsService(log, _dir.Join("gui-settings.json"));
        _settings = new SettingsService(new StalkerGammaSettings(), gui, log, _dir.Join("settings.json"), _ => null);
        _profile = _settings.CreateDefaultProfile(_dir.Join("games"), makeActive: true);
        _guard = new Mo2Guard(() => _mo2Running);
        var writer = new ModListWriter(_guard);
        _vm = new ModsViewModel(
            _settings,
            gui,
            log,
            new UltrawideFixService(log, writer),
            writer,
            _guard,
            new Mo2ProfileService(_sp.GetRequiredService<IHttpClientFactory>(), log),
            new NavigationService(),
            _dialogs
        );
    }

    public void Dispose()
    {
        _sp.Dispose();
        _dir.Dispose();
    }

    private string ModList => Path.Join(_profile.Gamma, "profiles", "G.A.M.M.A", "modlist.txt");

    private async Task LoadAsync(string text = List)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ModList)!);
        await File.WriteAllTextAsync(ModList, text, TestContext.Current.CancellationToken);
        foreach (var name in new[] { "Sky", "Radio", "Shaders" })
        {
            Directory.CreateDirectory(Path.Join(_profile.Gamma, "mods", name));
        }
        await _vm.OnNavigatedToAsync(null);
    }

    private ModRow Row(string name) => _vm.Mods.Single(m => m.Name == name);

    private string ReadList() => File.ReadAllText(ModList);

    [Fact]
    public async Task Load_ShowsMo2OrderWithSeparatorsAsGroups()
    {
        await LoadAsync();

        Assert.Equal(
            ["Unmanaged: DLC", "2- Visual", "Unnamed entry", "Shaders", "1- Audio", "Radio", "Sky"],
            _vm.VisibleMods.Select(m => m.DisplayName)
        );
        Assert.Same(Row("2- Visual_separator"), Row("Shaders").Group);
        Assert.Same(Row("1- Audio_separator"), Row("Sky").Group);
        Assert.Equal("3 of 4 enabled", _vm.EnabledSummary);
        Assert.Equal("G.A.M.M.A", _vm.SelectedProfile?.Name);
        Assert.True(_vm.SelectedProfile?.IsGammaTarget);
    }

    [Fact]
    public async Task Toggle_SavesOnlyThatLine()
    {
        await LoadAsync();

        Row("Radio").Enabled = true;
        await _vm.PendingSave;

        Assert.Equal(List.Replace("-Radio", "+Radio"), ReadList());
    }

    [Fact]
    public async Task WhileMo2IsOpen_CheckboxesAreReadOnlyAndNothingIsWritten()
    {
        await LoadAsync();
        _mo2Running = true;
        _guard.NotifyChanged();

        Assert.False(_vm.CanEdit);
        Row("Radio").Enabled = true;
        await _vm.PendingSave;

        Assert.Equal(List, ReadList());
        Assert.Equal("Not saved", _vm.NoticeTitle);
        Assert.False(Row("Radio").Enabled);
    }

    [Fact]
    public async Task RemoveFromProfile_TakesTheLineOutButKeepsTheFiles()
    {
        await LoadAsync();
        _vm.SelectedMod = Row("Radio");

        await _vm.RemoveSelectedCommand.ExecuteAsync(null);

        Assert.Equal(List.Replace("-Radio\n", ""), ReadList());
        Assert.True(Directory.Exists(Path.Join(_profile.Gamma, "mods", "Radio")));
        Assert.Equal(["Remove from profile?"], _dialogs.Asked);
    }

    [Fact]
    public async Task RemoveFromProfile_Cancelled_ChangesNothing()
    {
        await LoadAsync();
        _dialogs.ConfirmResult = false;
        _vm.SelectedMod = Row("Radio");

        await _vm.RemoveSelectedCommand.ExecuteAsync(null);

        Assert.Equal(List, ReadList());
    }

    [Fact]
    public async Task DeleteFiles_RemovesTheFolderAndTheLine()
    {
        await LoadAsync();
        _vm.SelectedMod = Row("Radio");

        await _vm.DeleteSelectedFilesCommand.ExecuteAsync(null);

        Assert.False(Directory.Exists(Path.Join(_profile.Gamma, "mods", "Radio")));
        Assert.True(Directory.Exists(Path.Join(_profile.Gamma, "mods", "Sky")));
        Assert.Equal(List.Replace("-Radio\n", ""), ReadList());
    }

    [Fact]
    public async Task DeleteFiles_IsImpossibleForEmptyNamesSeparatorsAndMissingFolders()
    {
        await LoadAsync(List + "+Not downloaded\n");

        foreach (var name in new[] { "", "1- Audio_separator", "Not downloaded" })
        {
            _vm.SelectedMod = Row(name);
            Assert.False(_vm.DeleteSelectedFilesCommand.CanExecute(null), name);
        }
        Assert.True(Directory.Exists(Path.Join(_profile.Gamma, "mods")));
    }

    [Fact]
    public async Task EnableShown_NeedsAFilterAndOnlyTouchesWhatItShows()
    {
        await LoadAsync();
        Assert.False(_vm.SetShownCommand.CanExecute("on"));

        _vm.Filter = "radio";
        _vm.SetShownCommand.Execute("on");
        await _vm.PendingSave;

        Assert.Equal(List.Replace("-Radio", "+Radio"), ReadList());
    }

    [Fact]
    public async Task CollapseGroups_LeavesOnlyHeadingsAndUnmanagedLines()
    {
        await LoadAsync();

        _vm.GroupsCollapsed = true;

        Assert.Equal(["Unmanaged: DLC", "2- Visual", "1- Audio"], _vm.VisibleMods.Select(m => m.DisplayName));
    }

    [Fact]
    public async Task WithoutAModList_ShowsTheEmptyState()
    {
        Directory.CreateDirectory(Path.Join(_profile.Gamma, "profiles", "G.A.M.M.A"));

        await _vm.OnNavigatedToAsync(null);

        Assert.True(_vm.ShowEmptyState);
        Assert.False(_vm.HasMods);
        Assert.False(_vm.RemoveSelectedCommand.CanExecute(null));
    }
}
