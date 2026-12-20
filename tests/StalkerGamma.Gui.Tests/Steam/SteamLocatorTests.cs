using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Steam;

public sealed class SteamLocatorTests : IDisposable
{
    private readonly TempDir _home = new();

    public void Dispose() => _home.Dispose();

    private string Root => _home.Join(".local", "share", "Steam");

    private void MakeSteam(string root)
    {
        Directory.CreateDirectory(Path.Join(root, "steamapps"));
        Directory.CreateDirectory(Path.Join(root, "config"));
    }

    private void WriteUsers(params (long Id64, string Persona, bool MostRecent, long Timestamp)[] users)
    {
        var body = string.Concat(
            users.Select(u =>
                $$"""
                	"{{u.Id64}}"
                	{
                		"AccountName"		"{{u.Persona.ToLowerInvariant()}}"
                		"PersonaName"		"{{u.Persona}}"
                		"MostRecent"		"{{(u.MostRecent ? 1 : 0)}}"
                		"Timestamp"		"{{u.Timestamp}}"
                	}

                """
            )
        );
        File.WriteAllText(Path.Join(Root, "config", "loginusers.vdf"), "\"users\"\n{\n" + body + "}\n");
    }

    private void MakeUserdata(string id3) => Directory.CreateDirectory(Path.Join(Root, "userdata", id3));

    [Fact]
    public void Discover_NoSteam_IsEmpty()
    {
        var discovery = new SteamLocator(_home.Path).Discover();

        Assert.Null(discovery.Root);
        Assert.Empty(discovery.Users);
        Assert.Null(discovery.Installation());
    }

    [Fact]
    public void Discover_FollowsTheDotSteamLink()
    {
        MakeSteam(Root);
        Directory.CreateDirectory(_home.Join(".steam"));
        Directory.CreateSymbolicLink(_home.Join(".steam", "steam"), Root);

        Assert.Equal(Root, new SteamLocator(_home.Path).Discover().Root);
    }

    [Fact]
    public void Discover_DefaultIsTheNewestSignInAndMostRecentIsKeptApart()
    {
        MakeSteam(Root);
        WriteUsers((76561198000000001, "Strelok", true, 1_700_000_000), (76561198000000002, "Scar", false, 1_800_000_000));
        MakeUserdata("39734273");
        MakeUserdata("39734274");

        var discovery = new SteamLocator(_home.Path).Discover();

        Assert.Equal(["39734274", "39734273"], discovery.Users.Select(u => u.Id3));
        Assert.Equal("39734274", discovery.DefaultUserId);
        Assert.Equal("39734273", discovery.MostRecentUserId);
        Assert.Equal("Scar", discovery.User("39734274")?.DisplayName);
        Assert.Equal(new SteamInstallation(Root, "39734273"), discovery.Installation("39734273"));
    }

    [Fact]
    public void ReadUsers_SkipsAccountsWithoutUserdata()
    {
        MakeSteam(Root);
        WriteUsers((76561198000000001, "Strelok", true, 1), (76561198000000002, "Scar", false, 2));
        MakeUserdata("39734273");

        var user = Assert.Single(SteamLocator.ReadUsers(Root));
        Assert.Equal("39734273", user.Id3);
    }

    [Fact]
    public void ReadUsers_WithoutLoginUsers_FallsBackToUserdataFolders()
    {
        MakeSteam(Root);
        MakeUserdata("12345");
        MakeUserdata("0");
        MakeUserdata("anonymous");

        var user = Assert.Single(SteamLocator.ReadUsers(Root));
        Assert.Equal("12345", user.Id3);
        Assert.Null(user.PersonaName);
    }

    [Fact]
    public void Discover_FlatpakOnly_ReportsItWithoutARoot()
    {
        var flatpak = _home.Join(".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam");
        MakeSteam(flatpak);

        var discovery = new SteamLocator(_home.Path).Discover();

        Assert.Null(discovery.Root);
        Assert.Equal(flatpak, discovery.FlatpakRoot);
    }
}
