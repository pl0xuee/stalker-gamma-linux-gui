using StalkerGamma.Gui.Services.Mods;

namespace StalkerGamma.Gui.Tests.Mods;

public sealed class ModFoldersTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string Gamma => _dir.Join("gamma");

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("../x")]
    [InlineData("a/../../b")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("Audio_separator")]
    public void ResolveModDir_RefusesNamesThatAreNotOneModFolder(string name)
    {
        Assert.Null(ModFolders.ResolveModDir(Gamma, name));
    }

    [Theory]
    [InlineData("G.A.M.M.A. FDDA Rework ")]
    [InlineData("449- Dynamic Aspect Ratio Tweaks (fixes for widescreen) - bellyillish")]
    [InlineData(".hidden")]
    public void ResolveModDir_KeepsTheNameExactly(string name)
    {
        Assert.Equal(Path.Join(Gamma, "mods", name), ModFolders.ResolveModDir(Gamma, name));
    }

    [Fact]
    public void ProfilesListing_FindsOtherProfilesListingTheExactName()
    {
        _dir.WriteFile("gamma/profiles/A/modlist.txt", "+Mod\n");
        _dir.WriteFile("gamma/profiles/B/modlist.txt", "-Mod\n");
        _dir.WriteFile("gamma/profiles/C/modlist.txt", "+Mod 2\n+Mo\n#Mod\n");
        _dir.WriteFile("gamma/profiles/D/plugins.txt", "x");

        var listing = ModFolders.ProfilesListing(Gamma, ["A", "B", "C", "D"], "Mod", except: "A");

        Assert.Equal(["B"], listing);
    }

    [Theory]
    [InlineData("1- Audio_separator", true)]
    [InlineData("Audio_separator ", false)]
    [InlineData("Separator mod", false)]
    public void IsSeparator_MatchesMo2Suffix(string name, bool expected)
    {
        Assert.Equal(expected, ModFolders.IsSeparator(name));
    }

    [Fact]
    public void DisplayPath_ShortensTheHomeFolder()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Assert.Equal("~/Games/gamma", ModFolders.DisplayPath(Path.Join(home, "Games", "gamma")));
        Assert.Equal("/opt/gamma", ModFolders.DisplayPath("/opt/gamma"));
    }
}
