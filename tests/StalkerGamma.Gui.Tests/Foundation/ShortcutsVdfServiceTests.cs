using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class ShortcutsVdfServiceTests : IDisposable
{
    private readonly TempDir _root = new();
    private readonly SteamInstallation _steam;
    private readonly ShortcutsVdfService _service = new();

    public ShortcutsVdfServiceTests() => _steam = new SteamInstallation(_root.Path, "12345678");

    public void Dispose() => _root.Dispose();

    private SteamShortcut Upsert(string appName = "STALKER GAMMA", string launchOptions = "%command%") =>
        _service.Upsert(_steam, appName, "/games/gamma/ModOrganizer.exe", "/games/gamma", launchOptions);

    private Dictionary<string, object> ReadShortcuts()
    {
        var root = BinaryVdf.Read(File.ReadAllBytes(_steam.ShortcutsVdfPath));
        return Assert.IsType<Dictionary<string, object>>(root["shortcuts"]);
    }

    [Fact]
    public void List_WithoutShortcutsFile_IsEmpty()
    {
        Assert.Empty(_service.List(_steam));
    }

    [Fact]
    public void Upsert_CreatesTaggedShortcutWithNegativeAppId()
    {
        var shortcut = Upsert();

        Assert.True(shortcut.SignedAppId < 0);
        Assert.Equal(shortcut.SignedAppId + 4294967296L, shortcut.UnsignedAppId);
        var entry = Assert.IsType<Dictionary<string, object>>(ReadShortcuts()["0"]);
        Assert.Equal("\"/games/gamma/ModOrganizer.exe\"", entry["Exe"]);
        Assert.Equal("\"/games/gamma\"", entry["StartDir"]);
        Assert.Equal("%command%", entry["LaunchOptions"]);
        var tags = Assert.IsType<Dictionary<string, object>>(entry["tags"]);
        Assert.Equal("StalkerGammaGui", tags["0"]);
    }

    [Fact]
    public void List_ReturnsUnquotedPaths()
    {
        var created = Upsert();

        var listed = Assert.Single(_service.List(_steam));
        Assert.Equal(created.SignedAppId, listed.SignedAppId);
        Assert.Equal("STALKER GAMMA", listed.AppName);
        Assert.Equal("/games/gamma/ModOrganizer.exe", listed.Exe);
        Assert.Equal("/games/gamma", listed.StartDir);
    }

    [Fact]
    public void Upsert_SameName_KeepsAppIdAndTheUsersOwnFields()
    {
        var first = Upsert();
        var shortcuts = ReadShortcuts();
        var entry = Assert.IsType<Dictionary<string, object>>(shortcuts["0"]);
        entry["LastPlayTime"] = 1_700_000_000;
        entry["icon"] = "/home/me/custom.png";
        File.WriteAllBytes(
            _steam.ShortcutsVdfPath,
            BinaryVdf.Write(new Dictionary<string, object> { ["shortcuts"] = shortcuts })
        );

        var second = Upsert(appName: "stalker gamma", launchOptions: "gamemoderun %command%");

        Assert.Equal(first.SignedAppId, second.SignedAppId);
        var rewritten = Assert.IsType<Dictionary<string, object>>(Assert.Single(ReadShortcuts()).Value);
        Assert.Equal(1_700_000_000, rewritten["LastPlayTime"]);
        Assert.Equal("/home/me/custom.png", rewritten["icon"]);
        Assert.Equal("gamemoderun %command%", rewritten["LaunchOptions"]);
    }

    [Fact]
    public void Upsert_KeepsOtherShortcutsAndAppendsAfterTheHighestKey()
    {
        var other = new Dictionary<string, object>
        {
            ["appid"] = -42,
            ["AppName"] = "Some Other Game",
            ["Exe"] = "\"/games/other.exe\"",
            ["LastPlayTime"] = 5L,
        };
        Directory.CreateDirectory(_steam.UserConfigDir);
        File.WriteAllBytes(
            _steam.ShortcutsVdfPath,
            BinaryVdf.Write(
                new Dictionary<string, object>
                {
                    ["shortcuts"] = new Dictionary<string, object> { ["3"] = other },
                }
            )
        );

        Upsert();

        var shortcuts = ReadShortcuts();
        Assert.Equal(["3", "4"], shortcuts.Keys.Order());
        var kept = Assert.IsType<Dictionary<string, object>>(shortcuts["3"]);
        Assert.Equal("Some Other Game", kept["AppName"]);
        Assert.Equal(5L, kept["LastPlayTime"]);
        Assert.Equal(2, _service.List(_steam).Count);
    }

    [Fact]
    public void Upsert_BacksUpTheExistingFile()
    {
        Upsert();
        var before = File.ReadAllBytes(_steam.ShortcutsVdfPath);

        Upsert(launchOptions: "-dx11");

        var backup = Assert.Single(Directory.GetFiles(Path.Join(_steam.UserConfigDir, "backups"), "shortcuts_*.bak"));
        Assert.Equal(before, File.ReadAllBytes(backup));
    }

    [Fact]
    public void Upsert_OnTruncatedFile_RefusesToOverwriteIt()
    {
        Upsert();
        var full = File.ReadAllBytes(_steam.ShortcutsVdfPath);
        File.WriteAllBytes(_steam.ShortcutsVdfPath, full[..^2]);

        Assert.Throws<InvalidDataException>(() => Upsert());

        Assert.Equal(full[..^2], File.ReadAllBytes(_steam.ShortcutsVdfPath));
    }
}
