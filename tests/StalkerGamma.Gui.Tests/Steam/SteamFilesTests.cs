using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Steam;

/// <summary>Writing and removing the shortcut and its Proton setting, and the backups taken first.</summary>
public sealed class SteamFilesTests : IDisposable
{
    private readonly TempDir _root = new();
    private readonly SteamInstallation _steam;
    private readonly ShortcutsVdfService _shortcuts = new();
    private readonly ConfigVdfService _config = new();

    public SteamFilesTests()
    {
        _steam = new SteamInstallation(_root.Path, "12345678");
        _root.WriteFile(
            "config/config.vdf",
            """
            "InstallConfigStore"
            {
            	"Software"
            	{
            		"Valve"
            		{
            			"Steam"
            			{
            				"Note"		"a { brace in a value"
            				"CompatToolMapping"
            				{
            					"0"
            					{
            						"name"		"proton_experimental"
            						"config"		""
            						"priority"		"75"
            					}
            				}
            			}
            		}
            	}
            }

            """
        );
    }

    public void Dispose() => _root.Dispose();

    private string Config => File.ReadAllText(_steam.ConfigVdfPath);

    private string[] Backups(string prefix) =>
        Directory.GetFiles(Path.Join(Path.GetDirectoryName(_steam.ConfigVdfPath), "backups"), $"{prefix}_*.bak");

    [Fact]
    public void SetCompatTool_RunAgain_LeavesTheFileByteForByte()
    {
        _config.SetCompatTool(_steam, 4000000000, "GE-Proton10-4");
        var first = Config;

        _config.SetCompatTool(_steam, 4000000000, "GE-Proton10-4");

        Assert.Equal(first, Config);
        Assert.Equal("GE-Proton10-4", _config.GetCompatTool(_steam, 4000000000));
        Assert.Equal("proton_experimental", _config.GetCompatTool(_steam, 0));
        Assert.Contains("\"Note\"\t\t\"a { brace in a value\"", Config);
    }

    [Fact]
    public void RemoveCompatTool_RemovesOnlyThatApp()
    {
        _config.SetCompatTool(_steam, 4000000000, "GE-Proton10-4");

        Assert.True(_config.RemoveCompatTool(_steam, 4000000000));

        Assert.Null(_config.GetCompatTool(_steam, 4000000000));
        Assert.Equal("proton_experimental", _config.GetCompatTool(_steam, 0));
    }

    [Fact]
    public void RemoveCompatTool_NothingToRemove_LeavesTheFileAlone()
    {
        var before = Config;

        Assert.False(_config.RemoveCompatTool(_steam, 4000000000));

        Assert.Equal(before, Config);
        Assert.False(Directory.Exists(Path.Join(_root.Path, "config", "backups")));
    }

    [Fact]
    public void Upsert_EmptyName_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => _shortcuts.Upsert(_steam, " ", "/g/ModOrganizer.exe", "/g", "%command%"));
        Assert.False(File.Exists(_steam.ShortcutsVdfPath));
    }

    [Fact]
    public void Upsert_RenamedShortcutForTheSameExe_IsUpdatedInPlace()
    {
        var first = _shortcuts.Upsert(_steam, "STALKER GAMMA", "/g/ModOrganizer.exe", "/g", "%command%");

        var second = _shortcuts.Upsert(_steam, "GAMMA", "/g/ModOrganizer.exe", "/g", "%command%");

        Assert.Equal(first.SignedAppId, second.SignedAppId);
        var entry = Assert.Single(_shortcuts.Read(_steam));
        Assert.Equal("GAMMA", entry.AppName);
        Assert.True(entry.HasOwnTag);
    }

    [Fact]
    public void Remove_RenumbersTheRest()
    {
        _shortcuts.Upsert(_steam, "First", "/a/first.exe", "/a", "");
        _shortcuts.Upsert(_steam, "STALKER GAMMA", "/g/ModOrganizer.exe", "/g", "%command%");
        _shortcuts.Upsert(_steam, "Last", "/b/last.exe", "/b", "");

        var removed = _shortcuts.Remove(_steam, e => e.AppName == "STALKER GAMMA");

        Assert.Equal("STALKER GAMMA", Assert.Single(removed).AppName);
        var root = BinaryVdf.Read(File.ReadAllBytes(_steam.ShortcutsVdfPath));
        var shortcuts = Assert.IsType<Dictionary<string, object>>(root["shortcuts"]);
        Assert.Equal(["0", "1"], shortcuts.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["First", "Last"], _shortcuts.Read(_steam).Select(e => e.AppName));
    }

    [Fact]
    public void Remove_NoMatch_DoesNotRewrite()
    {
        _shortcuts.Upsert(_steam, "First", "/a/first.exe", "/a", "");
        var before = File.ReadAllBytes(_steam.ShortcutsVdfPath);

        Assert.Empty(_shortcuts.Remove(_steam, _ => false));

        Assert.Equal(before, File.ReadAllBytes(_steam.ShortcutsVdfPath));
        Assert.False(Directory.Exists(Path.Join(_steam.UserConfigDir, "backups")));
    }

    [Fact]
    public void Rotate_KeepsTheNewestFive()
    {
        var made = Enumerable.Range(0, 7).Select(_ => SteamFileBackup.Rotate(_steam.ConfigVdfPath, "config")).ToList();

        Assert.Equal(7, made.Distinct().Count());
        Assert.Equal(made.Skip(2).Order(StringComparer.Ordinal), Backups("config").Order(StringComparer.Ordinal));
    }
}
