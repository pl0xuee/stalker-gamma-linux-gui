using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Steam;

public sealed class ValveProtonCatalogTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string SteamRoot => _dir.Join("Steam");

    private void AddValve(string library, string folder, bool withManifest = true)
    {
        _dir.WriteFile(Path.Join(library, "steamapps", "common", folder, "proton"), "#!/bin/sh\n");
        if (withManifest)
        {
            _dir.WriteFile(Path.Join(library, "steamapps", "common", folder, "toolmanifest.vdf"), "\"manifest\"\n{\n}\n");
        }
    }

    private void AddCustom(string root, string internalName)
    {
        _dir.WriteFile(Path.Join(root, internalName, "proton"), "#!/bin/sh\n");
        _dir.WriteFile(
            Path.Join(root, internalName, "compatibilitytool.vdf"),
            $"\"compatibilitytools\"\n{{\n\"compat_tools\"\n{{\n\"{internalName}\"\n{{\n\"display_name\" \"{internalName}\"\n}}\n}}\n}}\n"
        );
    }

    private void WriteLibraries(params string[] paths) =>
        _dir.WriteFile(
            Path.Join("Steam", "steamapps", "libraryfolders.vdf"),
            "\"libraryfolders\"\n{\n"
                + string.Concat(paths.Select((p, i) => $"\t\"{i}\"\n\t{{\n\t\t\"path\"\t\t\"{p}\"\n\t}}\n"))
                + "}\n"
        );

    [Theory]
    [InlineData("Proton - Experimental", "proton_experimental")]
    [InlineData("Proton Hotfix", "proton_hotfix")]
    [InlineData("Proton 9.0", "proton_9")]
    [InlineData("Proton 8.0", "proton_8")]
    [InlineData("Proton 6.3", "proton_63")]
    [InlineData("Proton 5.13", "proton_513")]
    [InlineData("Proton EasyAntiCheat Runtime", null)]
    [InlineData("Steam Linux Runtime 3.0 (sniper)", null)]
    public void ValveInternalName_MatchesSteamsNames(string folder, string? expected)
    {
        Assert.Equal(expected, CompatToolCatalog.ValveInternalName(folder));
    }

    [Fact]
    public void Scan_RanksCachyOsGeExperimentalThenNumberedValve()
    {
        AddValve("Steam", "Proton 8.0");
        AddValve("Steam", "Proton 9.0");
        AddValve("Steam", "Proton - Experimental");
        AddCustom(Path.Join("Steam", "compatibilitytools.d"), "luxtorpeda");
        AddCustom(Path.Join("Steam", "compatibilitytools.d"), "GE-Proton10-4");
        AddCustom(Path.Join("Steam", "compatibilitytools.d"), "proton-cachyos-10.0");

        var tools = new CompatToolCatalog([]).Scan(SteamRoot);

        Assert.Equal(
            ["proton-cachyos-10.0", "GE-Proton10-4", "proton_experimental", "proton_9", "proton_8", "luxtorpeda"],
            tools.Select(t => t.InternalName)
        );
        Assert.True(tools.Single(t => t.InternalName == "proton_9").IsValve);
        Assert.Equal("Proton 9.0", tools.Single(t => t.InternalName == "proton_9").DisplayName);
    }

    [Fact]
    public void Scan_FindsValveProtonInOtherLibraries()
    {
        var games = _dir.Join("Games");
        WriteLibraries(SteamRoot, games);
        AddValve("Games", "Proton 9.0");

        var tool = Assert.Single(new CompatToolCatalog([]).Scan(SteamRoot));
        Assert.Equal(Path.Join(games, "steamapps", "common", "Proton 9.0"), tool.Directory);
    }

    [Fact]
    public void Scan_SkipsValveFoldersWithoutManifest()
    {
        AddValve("Steam", "Proton 9.0", withManifest: false);

        Assert.Empty(new CompatToolCatalog([]).Scan(SteamRoot));
    }

    [Fact]
    public void Scan_SearchesTheExtraRoots()
    {
        AddCustom("extra", "GE-Proton9-20");

        var tool = Assert.Single(new CompatToolCatalog([_dir.Join("extra")]).Scan(SteamRoot));
        Assert.Equal("GE-Proton9-20", tool.InternalName);
    }

    [Fact]
    public void LibraryFolders_AlwaysHasTheSteamFolder()
    {
        WriteLibraries(SteamRoot + "/", _dir.Join("Games"));

        Assert.Equal([SteamRoot, _dir.Join("Games")], CompatToolCatalog.LibraryFolders(SteamRoot));
    }

    [Fact]
    public void LibraryFolders_DamagedFile_IsJustTheSteamFolder()
    {
        _dir.WriteFile(Path.Join("Steam", "steamapps", "libraryfolders.vdf"), "\"libraryfolders\"\n{\n\t\"0\"\n");

        Assert.Equal([SteamRoot], CompatToolCatalog.LibraryFolders(SteamRoot));
    }
}
