using StalkerGamma.Gui.Services.Mods;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Tests.Mods;

public sealed class Mo2ProfileFoldersTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string Profiles => _dir.Join("gamma", "profiles");

    [Fact]
    public async Task Duplicate_CopiesEveryFileAndFolder()
    {
        _dir.WriteFile("gamma/profiles/A/modlist.txt", "+Mod\n");
        _dir.WriteFile("gamma/profiles/A/saves/quick.scop", "save");

        await Mo2ProfileFolders.DuplicateAsync(Path.Join(Profiles, "A"), Path.Join(Profiles, "B"), TestContext.Current.CancellationToken);

        Assert.Equal("+Mod\n", File.ReadAllText(Path.Join(Profiles, "B", "modlist.txt")));
        Assert.Equal("save", File.ReadAllText(Path.Join(Profiles, "B", "saves", "quick.scop")));
        Assert.Equal(["A", "B"], Directory.GetDirectories(Profiles).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task Duplicate_ThatFails_LeavesNoTargetAndNoTempFolder()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
        {
            Assert.Skip("Needs a file the test user can't read: Unix permissions, not as root.");
            return;
        }
        _dir.WriteFile("gamma/profiles/A/modlist.txt", "+Mod\n");
        var locked = _dir.WriteFile("gamma/profiles/A/zz-locked.ini", "x");
        File.SetUnixFileMode(locked, UnixFileMode.None);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Mo2ProfileFolders.DuplicateAsync(Path.Join(Profiles, "A"), Path.Join(Profiles, "B"), TestContext.Current.CancellationToken)
        );

        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.Equal(["A"], Directory.GetFileSystemEntries(Profiles).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Duplicate_OntoAnExistingProfile_Refuses()
    {
        _dir.WriteFile("gamma/profiles/A/modlist.txt", "+A\n");
        _dir.WriteFile("gamma/profiles/B/modlist.txt", "+B\n");

        await Assert.ThrowsAsync<IOException>(() =>
            Mo2ProfileFolders.DuplicateAsync(Path.Join(Profiles, "A"), Path.Join(Profiles, "B"), TestContext.Current.CancellationToken)
        );

        Assert.Equal("+B\n", File.ReadAllText(Path.Join(Profiles, "B", "modlist.txt")));
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("Hardcore", null)]
    [InlineData("  Hardcore  ", null)]
    [InlineData("ironman", "A profile with that name already exists.")]
    [InlineData("a/b", "Leave out these characters: / \\ : * ? \" < > |")]
    [InlineData("a:b", "Leave out these characters: / \\ : * ? \" < > |")]
    [InlineData(".hidden", "Names can't start or end with a dot.")]
    [InlineData("name.", "Names can't start or end with a dot.")]
    [InlineData("a..b", "Leave out \"..\" and control characters.")]
    [InlineData("a\tb", "Leave out \"..\" and control characters.")]
    public void ValidateNewName(string name, string? error)
    {
        Assert.Equal(error, Mo2ProfileFolders.ValidateNewName(name, ["G.A.M.M.A", "Ironman"]));
    }

    [Theory]
    [InlineData(false, false, null)]
    [InlineData(true, false, Mo2ProfileFolders.InUseReason)]
    [InlineData(false, true, Mo2ProfileFolders.GammaTargetReason)]
    [InlineData(true, true, Mo2ProfileFolders.InUseReason)]
    public void DeleteBlockedReason_GuardsInUseAndGammaProfiles(bool inUse, bool gammaTarget, string? reason)
    {
        Assert.Equal(reason, Mo2ProfileFolders.DeleteBlockedReason(inUse, gammaTarget));
    }

    [Fact]
    public void Describe_CountsModsButNotSeparatorsOrUnmanagedLines()
    {
        _dir.WriteFile("gamma/profiles/A/modlist.txt", "# header\n+A\n-B\n+C\n+1- Audio_separator\n*Unmanaged: DLC\n\n");
        _dir.WriteFile("gamma/profiles/Empty/settings.ini", "");
        var layout = new GammaLayout(_dir.Join("gamma"));

        var a = Mo2ProfileFolders.Describe(layout, "A");
        var empty = Mo2ProfileFolders.Describe(layout, "Empty");

        Assert.Equal("2 of 3 on", Mo2ProfileFolders.ModsCaption(a));
        Assert.Equal("No mod list", Mo2ProfileFolders.ModsCaption(empty));
        Assert.Matches(@"^Changed \d{1,2} [A-Z][a-z]{2} \d{4}$", Mo2ProfileFolders.ModifiedCaption(a));
    }

    [Fact]
    public void Visible_HidesDotFolders()
    {
        Assert.Equal(["A", "B"], Mo2ProfileFolders.Visible(["A", ".B.copy-1234", "B"]));
    }
}
