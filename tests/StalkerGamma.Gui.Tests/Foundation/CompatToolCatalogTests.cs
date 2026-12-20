using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class CompatToolCatalogTests : IDisposable
{
    private readonly TempDir _steam = new();

    public void Dispose() => _steam.Dispose();

    private void AddTool(string folder, string internalName, string? displayName = null, bool withProton = true)
    {
        var display = displayName is null ? "" : $"\n      \"display_name\" \"{displayName}\"";
        _steam.WriteFile(
            $"compatibilitytools.d/{folder}/compatibilitytool.vdf",
            $$"""
            "compatibilitytools"
            {
              "compat_tools"
              {
                "{{internalName}}"
                {
                  "install_path" "."{{display}}
                  "from_oslist" "windows"
                  "to_oslist" "linux"
                }
              }
            }
            """
        );
        if (withProton)
        {
            _steam.WriteFile($"compatibilitytools.d/{folder}/proton", "#!/bin/sh\n");
        }
    }

    // Only look at tools from this test's Steam root; a CI machine may have system-wide ones.
    private List<CompatTool> Scan() =>
        new CompatToolCatalog()
            .Scan(_steam.Path)
            .Where(t => t.Directory.StartsWith(_steam.Path, StringComparison.Ordinal))
            .ToList();

    [Fact]
    public void Scan_RanksCachyOsThenGeThenOthers_NewestFirst()
    {
        AddTool("proton_tkg", "proton_tkg_9.5", "Proton TKG 9.5");
        AddTool("GE-Proton9-27", "GE-Proton9-27", "GE-Proton9-27");
        AddTool("GE-Proton10-3", "GE-Proton10-3", "GE-Proton10-3");
        AddTool("GE-Proton10-10", "GE-Proton10-10", "GE-Proton10-10");
        AddTool("cachyos-9", "proton-cachyos-9.0-20241201-slr", "proton-cachyos 9.0");
        AddTool("cachyos-10", "proton-cachyos-10.0-20250714-slr", "proton-cachyos 10.0");

        var names = Scan().Select(t => t.InternalName).ToList();

        Assert.Equal(
            [
                "proton-cachyos-10.0-20250714-slr",
                "proton-cachyos-9.0-20241201-slr",
                "GE-Proton10-10",
                "GE-Proton10-3",
                "GE-Proton9-27",
                "proton_tkg_9.5",
            ],
            names
        );
    }

    [Fact]
    public void Scan_VersionNumbersBeyondInt64_DoNotThrow()
    {
        AddTool("GE-Proton-huge", "GE-Proton-99999999999999999999");
        AddTool("GE-Proton10-1", "GE-Proton10-1");

        var names = Scan().Select(t => t.InternalName).ToList();

        Assert.Equal(["GE-Proton-99999999999999999999", "GE-Proton10-1"], names);
    }

    [Fact]
    public void Scan_SkipsFoldersWithoutProtonScriptOrManifest()
    {
        AddTool("no-proton", "GE-Proton8-1", withProton: false);
        _steam.WriteFile("compatibilitytools.d/no-manifest/proton", "#!/bin/sh\n");
        AddTool("ok", "GE-Proton8-2");

        var tool = Assert.Single(Scan());
        Assert.Equal("GE-Proton8-2", tool.InternalName);
        Assert.Equal(Path.Join(_steam.Path, "compatibilitytools.d", "ok", "proton"), tool.ProtonBinary);
    }

    [Fact]
    public void Scan_WithoutDisplayName_FallsBackToInternalName()
    {
        AddTool("ge", "GE-Proton10-4");

        var tool = Assert.Single(Scan());
        Assert.Equal("GE-Proton10-4", tool.DisplayName);
        Assert.Equal("GE-Proton10-4", tool.ToString());
    }

    [Fact]
    public void Scan_SameInternalNameTwice_IsListedOnce()
    {
        AddTool("copy-a", "GE-Proton10-4");
        AddTool("copy-b", "GE-Proton10-4");

        Assert.Single(Scan());
    }

    [Fact]
    public void Scan_MissingSteamRoot_ReturnsNothingFromIt()
    {
        var catalog = new CompatToolCatalog();

        Assert.DoesNotContain(
            catalog.Scan(_steam.Join("does-not-exist")),
            t => t.Directory.StartsWith(_steam.Path, StringComparison.Ordinal)
        );
    }

    [Fact]
    public void PickBest_IsTheTopRankedTool_OrNullWhenNoneInstalled()
    {
        var catalog = new CompatToolCatalog();
        var ge = new CompatTool("GE-Proton10-4", "GE-Proton10-4", "/x");
        var tkg = new CompatTool("proton_tkg", "TKG", "/y");

        Assert.Same(ge, catalog.PickBest([ge, tkg]));
        Assert.Null(catalog.PickBest([]));
    }
}
