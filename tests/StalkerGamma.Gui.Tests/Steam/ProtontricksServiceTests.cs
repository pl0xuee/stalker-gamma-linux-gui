using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Steam;

public sealed class ProtontricksServiceTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Components_BaseHasTheCommunityGuideVerbs()
    {
        Assert.Equal(
            ["d3dcompiler_43", "d3dcompiler_47", "d3dx10", "d3dx11_43", "d3dx9", "vcrun2022"],
            ProtontricksService.Components(extras: false)
        );
    }

    [Fact]
    public void Components_WithExtras_AddsDx8vbAndQuartzLast()
    {
        var all = ProtontricksService.Components(extras: true);

        Assert.Equal(["dx8vb", "quartz"], all.Skip(ProtontricksService.BaseComponents.Length));
    }

    [Fact]
    public void ParseInstalled_MatchesWholeLinesOnly()
    {
        var installed = ProtontricksService.ParseInstalled(
            "# winetricks log\nd3dx9_43\r\nD3DCOMPILER_47\nExecuting w_do_call vcrun2022\n\n"
        );

        Assert.Contains("d3dx9_43", installed);
        Assert.Contains("d3dcompiler_47", installed);
        Assert.DoesNotContain("d3dx9", installed);
        Assert.DoesNotContain("vcrun2022", installed);
    }

    [Theory]
    [InlineData("protontricks (1.12.1)", "1.12.1")]
    [InlineData("protontricks (1.10.5.dev12+g3f0c)\n", "1.10.5.dev12+g3f0c")]
    [InlineData("command not found", null)]
    public void ParseVersion_ReadsTheVersionNumber(string output, string? expected)
    {
        Assert.Equal(expected, ProtontricksService.ParseVersion(output));
    }

    [Fact]
    public void MissingComponents_ReadsThePrefixLog()
    {
        var steam = new SteamInstallation(_dir.Path, "1");
        _dir.WriteFile("steamapps/compatdata/4000000000/pfx/winetricks.log", "d3dx9\nquartz\n");
        var service = new ProtontricksService(new LogService(_dir.Join("gui.log")));

        var missing = service.MissingComponents(steam, 4000000000, ["d3dx9", "dx8vb", "quartz", "vcrun2022"]);

        Assert.Equal(["dx8vb", "vcrun2022"], missing);
    }

    [Fact]
    public void MissingComponents_WithoutPrefix_IsEverything()
    {
        var steam = new SteamInstallation(_dir.Path, "1");
        var service = new ProtontricksService(new LogService(_dir.Join("gui.log")));

        Assert.Equal(["d3dx9", "quartz"], service.MissingComponents(steam, 1, ["d3dx9", "quartz"]));
    }

    [Fact]
    public void ManualCommand_UsesTheInstalledProtontricks()
    {
        var flatpak = new ProtontricksInfo(ProtontricksSource.Flatpak, "/usr/bin/flatpak", "1.12.1", []);

        Assert.Equal(
            "protontricks --no-bwrap 4000000000 -q d3dx9 quartz",
            ProtontricksService.ManualCommand(null, 4000000000, ["d3dx9", "quartz"])
        );
        Assert.Equal(
            "flatpak run com.github.Matoking.protontricks --no-bwrap 4000000000 -q d3dx9",
            ProtontricksService.ManualCommand(flatpak, 4000000000, ["d3dx9"])
        );
    }

    [Fact]
    public void Info_IsReadyOnlyWithEveryTool()
    {
        Assert.True(new ProtontricksInfo(ProtontricksSource.Native, "protontricks", null, []).Ready);
        Assert.False(new ProtontricksInfo(ProtontricksSource.Native, "protontricks", null, ["cabextract"]).Ready);
    }

    [Theory]
    [InlineData("Steam app with the given app ID could not be found", ProtontricksProblem.ShortcutNotFound)]
    [InlineData("Proton installation could not be found!", ProtontricksProblem.ProtonNotFound)]
    [InlineData("Steam installation directory could not be found. not found", ProtontricksProblem.SteamNotFound)]
    [InlineData("cp: write error: No space left on device", ProtontricksProblem.DiskFull)]
    [InlineData("sha256sum mismatch! Rename /x.exe and try again.", ProtontricksProblem.ChecksumMismatch)]
    [InlineData("curl: (6) Could not resolve host: download.microsoft.com", ProtontricksProblem.Download)]
    [InlineData("warning: wine cmd.exe /c echo '%AppData%' returned empty string", ProtontricksProblem.Unknown)]
    public void Classify_ReadsTheLikelyCause(string output, ProtontricksProblem expected) =>
        Assert.Equal(expected, ProtontricksService.Classify(output));

    [Fact]
    public void FailureMessage_Unknown_QuotesTheLastLineInsteadOfBlamingTheNetwork()
    {
        var message = ProtontricksService.FailureMessage(
            [new ComponentFailure("dx8vb", ProtontricksProblem.Unknown, "wine: could not load kernel32.dll")],
            Tool()
        );

        Assert.Contains("dx8vb", message);
        Assert.Contains("wine: could not load kernel32.dll", message);
        Assert.DoesNotContain("internet", message);
    }

    [Fact]
    public async Task InstallComponents_OneFailing_StillInstallsTheRestAndNamesOnlyThatOne()
    {
        var (service, steam, calls) = FakeProtontricks(fails: "dx8vb", output: "some winetricks error");

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.InstallComponentsAsync(Pt(), steam, Tool(), AppId, ["d3dx9", "dx8vb", "quartz"], null, TestContext.Current.CancellationToken)
        );

        Assert.Equal(["d3dx9", "dx8vb", "dx8vb", "quartz"], calls);
        Assert.Contains("dx8vb", e.Message);
        Assert.DoesNotContain("d3dx9", e.Message);
        Assert.DoesNotContain("quartz", e.Message);
        Assert.Equal(["dx8vb"], service.MissingComponents(steam, AppId, ["d3dx9", "dx8vb", "quartz"]));
    }

    [Fact]
    public async Task InstallComponents_ShortcutNotFound_StopsAtOnce()
    {
        var (service, steam, calls) = FakeProtontricks(fails: "*", output: "Steam app with the given app ID could not be found");

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.InstallComponentsAsync(Pt(), steam, Tool(), AppId, ["d3dx9", "quartz"], null, TestContext.Current.CancellationToken)
        );

        Assert.Equal(["d3dx9"], calls);
        Assert.Contains("can't find the GAMMA shortcut", e.Message);
    }

    [Fact]
    public async Task InstallComponents_SkipsWhatThePrefixHasAndRunsOneVerbPerCall()
    {
        var (service, steam, calls) = FakeProtontricks(fails: null, output: "");
        _dir.WriteFile($"steamapps/compatdata/{AppId}/pfx/winetricks.log", "d3dx9\n");
        var progress = new List<string>();

        await service.InstallComponentsAsync(Pt(), steam, Tool(), AppId, ["d3dx9", "dx8vb", "quartz"], progress.Add, TestContext.Current.CancellationToken);

        Assert.Equal(["dx8vb", "quartz"], calls);
        Assert.Equal(["Installing dx8vb (1 of 2)", "Installing quartz (2 of 2)"], progress);
    }

    private const long AppId = 4000000000;

    private static ProtontricksInfo Pt() => new(ProtontricksSource.Native, "protontricks", "1.12.0", []);

    private CompatTool Tool() => new("GE-Proton10-4", "GE-Proton10-4", _dir.Join("compatibilitytools.d", "GE-Proton10-4"));

    /// <summary>
    /// A protontricks stand-in that records the verb winetricks was asked for, the way the real
    /// one does, unless it's <paramref name="fails"/> (or "*" for every verb).
    /// </summary>
    private (ProtontricksService, SteamInstallation, List<string>) FakeProtontricks(string? fails, string output) =>
        FakeProtontricks((verb, _) => fails == "*" || verb == fails ? output : null);

    /// <summary>
    /// A protontricks stand-in: <paramref name="run"/> gets the verb and $PROTON_VERSION and returns
    /// null to install the verb, or the output of a failed run.
    /// </summary>
    private (ProtontricksService, SteamInstallation, List<string>) FakeProtontricks(Func<string, string?, string?> run)
    {
        var steam = new SteamInstallation(_dir.Path, "1");
        var calls = new List<string>();
        var pfx = _dir.Join("steamapps", "compatdata", AppId.ToString(), "pfx");
        var service = new ProtontricksService(new LogService(_dir.Join("gui.log")))
        {
            RunProcess = (psi, _, _, _) =>
            {
                Assert.Equal(["--no-bwrap", AppId.ToString(), "-q"], psi.ArgumentList.SkipLast(1));
                Assert.Equal(_dir.Path, psi.Environment["STEAM_DIR"]);
                var verb = psi.ArgumentList[^1];
                calls.Add(verb);
                psi.Environment.TryGetValue("PROTON_VERSION", out var proton);
                if (run(verb, proton) is { } output)
                {
                    return Task.FromResult(new ChildResult(1, "", output));
                }
                Directory.CreateDirectory(pfx);
                File.AppendAllText(Path.Join(pfx, "winetricks.log"), verb + "\n");
                return Task.FromResult(new ChildResult(0, "", ""));
            },
        };
        return (service, steam, calls);
    }

    private const string AppinfoCrash = """
        Traceback (most recent call last):
          File "/usr/lib/python3.14/site-packages/protontricks/steam.py", line 749, in find_steam_compat_tool_app
            section for section in iter_appinfo_sections(appinfo_path)
        FileNotFoundError: [Errno 2] No such file or directory: '/home/p/.local/share/Steam/appcache/appinfo.vdf'
        """;

    [Fact]
    public async Task InstallComponents_NamesTheProtonSoProtontricksSkipsSteamsAppinfo()
    {
        var seen = new List<string?>();
        var (service, steam, _) = FakeProtontricks((_, proton) =>
        {
            seen.Add(proton);
            return null;
        });

        await service.InstallComponentsAsync(Pt(), steam, Tool(), AppId, ["d3dx9", "quartz"], null, TestContext.Current.CancellationToken);

        Assert.Equal(["GE-Proton10-4", "GE-Proton10-4"], seen);
    }

    [Fact]
    public async Task InstallComponents_ProtontricksCrashingOnAppinfo_StopsAtOnceAndSaysToUpdateIt()
    {
        var (service, steam, calls) = FakeProtontricks(fails: "*", output: AppinfoCrash);

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.InstallComponentsAsync(Pt(), steam, Tool(), AppId, ["d3dx9", "quartz"], null, TestContext.Current.CancellationToken)
        );

        Assert.Equal(["d3dx9"], calls);
        Assert.Contains("Update protontricks to 1.15.2", e.Message);
    }

    [Fact]
    public async Task InstallComponents_ProtonNameUnknownToProtontricks_RetriesLettingItChoose()
    {
        var (service, steam, calls) = FakeProtontricks((_, proton) =>
            proton is null ? null : "$PROTON_VERSION was set but matching Proton installation could not be found."
        );

        await service.InstallComponentsAsync(Pt(), steam, Tool(), AppId, ["d3dx9", "quartz"], null, TestContext.Current.CancellationToken);

        Assert.Equal(["d3dx9", "d3dx9", "quartz"], calls);
    }

    [Theory]
    [InlineData("Traceback (most recent call last):\nKeyError: 'compat_tools'", ProtontricksProblem.Crashed)]
    [InlineData(AppinfoCrash, ProtontricksProblem.OutdatedForSteam)]
    [InlineData("$PROTON_VERSION was set but matching Proton installation could not be found.", ProtontricksProblem.ProtonNotFound)]
    public void Classify_ProtontricksCrashes(string output, ProtontricksProblem expected) =>
        Assert.Equal(expected, ProtontricksService.Classify(output));

    [Fact]
    public void ProtontricksName_ValveProton_IsTheAppmanifestName()
    {
        _dir.WriteFile(
            "steamapps/appmanifest_2805730.acf",
            "\"AppState\"\n{\n\t\"appid\"\t\"2805730\"\n\t\"name\"\t\"Proton 9.0 (Beta)\"\n\t\"installdir\"\t\"Proton 9.0\"\n}\n"
        );
        var valve = new CompatTool("proton_9", "Proton 9.0", _dir.Join("steamapps", "common", "Proton 9.0"), IsValve: true);
        var noManifest = new CompatTool("proton_experimental", "Proton - Experimental", _dir.Join("steamapps", "common", "Proton - Experimental"), IsValve: true);

        Assert.Equal("Proton 9.0 (Beta)", ProtontricksService.ProtontricksName(valve));
        Assert.Equal("Proton - Experimental", ProtontricksService.ProtontricksName(noManifest));
        Assert.Equal("GE-Proton10-4", ProtontricksService.ProtontricksName(Tool()));
    }

    [Fact]
    public void ManualCommand_WithTool_SetsProtonVersionAsAnAssignment()
    {
        var valve = new CompatTool("proton_9", "Proton 9.0", _dir.Join("steamapps", "common", "Proton 9.0"), IsValve: true);
        var flatpak = new ProtontricksInfo(ProtontricksSource.Flatpak, "/usr/bin/flatpak", "1.12.1", []);

        Assert.Equal(
            "PROTON_VERSION='Proton 9.0' protontricks --no-bwrap 4000000000 -q d3dx9",
            ProtontricksService.ManualCommand(null, 4000000000, ["d3dx9"], valve)
        );
        Assert.Equal(
            "flatpak run --env=PROTON_VERSION=GE-Proton10-4 com.github.Matoking.protontricks --no-bwrap 4000000000 -q d3dx9",
            ProtontricksService.ManualCommand(flatpak, 4000000000, ["d3dx9"], Tool())
        );
    }
}
