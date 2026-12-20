using System.Formats.Tar;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services.Maintenance;

namespace StalkerGamma.Gui.Tests.Tools;

public class OfflineBackupServiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly CliProfile _profile;

    public OfflineBackupServiceTests()
    {
        _profile = new CliProfile
        {
            Anomaly = _dir.Join("anomaly"),
            Gamma = _dir.Join("gamma"),
            Cache = _dir.Join("cache"),
            Mo2Profile = "G.A.M.M.A",
        };
    }

    public void Dispose() => _dir.Dispose();

    /// <summary>A cache a full install left: GAMMA's repo, an addon, and the profile's lists.</summary>
    private void WriteFullCache()
    {
        var repo = OfflineBackupService.GetStalkerGammaRepoPath(_profile.Cache);
        _dir.WriteFile(Path.GetRelativePath(_dir.Path, Path.Join(repo, "HEAD")), "ref: refs/heads/main\n");
        _dir.WriteFile("cache/addon-1.0.zip", "addon");
        _dir.WriteFile("cache/.hidden", "dotfile");
        _dir.WriteFile("gamma/profiles/G.A.M.M.A/modpack_maker_list.txt", "list");
        _dir.WriteFile("gamma/profiles/G.A.M.M.A/modlist.txt", "+Mod A\n");
    }

    [Fact]
    public void CheckSource_RefusesACacheWithoutGammasRepo()
    {
        _dir.WriteFile("cache/addon-1.0.zip");

        Assert.Contains("minimal install", OfflineBackupService.CheckSource(_profile), StringComparison.Ordinal);
    }

    [Fact]
    public void CheckSource_RefusesWithoutTheProfilesLists()
    {
        WriteFullCache();
        File.Delete(_dir.Join("gamma", "profiles", "G.A.M.M.A", "modlist.txt"));

        Assert.Contains("G.A.M.M.A profile folder", OfflineBackupService.CheckSource(_profile), StringComparison.Ordinal);
    }

    [Fact]
    public void CheckSource_AcceptsAFullCache()
    {
        WriteFullCache();

        Assert.Null(OfflineBackupService.CheckSource(_profile));
    }

    [Fact]
    public void CheckOutput_RefusesAnExistingFile()
    {
        var path = _dir.WriteFile("out.tar");

        Assert.Contains("already exists", OfflineBackupService.CheckOutput(path, 10, 1000), StringComparison.Ordinal);
    }

    [Fact]
    public void CheckOutput_RefusesWhenItWouldntFit()
    {
        Assert.Contains("enough free space", OfflineBackupService.CheckOutput(_dir.Join("out.tar"), 2000, 1000), StringComparison.Ordinal);
        Assert.Null(OfflineBackupService.CheckOutput(_dir.Join("out.tar"), 2000, 3000));
        Assert.Null(OfflineBackupService.CheckOutput(_dir.Join("out.tar"), 2000, null));
    }

    [Fact]
    public async Task CreateAsync_WritesTheWikiLayout()
    {
        WriteFullCache();
        var output = _dir.Join("out", "stalker-gamma-cache.tar");
        var progress = new List<double>();

        var result = await OfflineBackupService.CreateAsync(_profile, output, progress.Add, TestContext.Current.CancellationToken);

        Assert.Equal(output, result.Path);
        Assert.Equal(5, result.Files);
        Assert.False(File.Exists(output + ".partial"));
        Assert.Equal(1, progress[^1]);
        var names = new List<string>();
        await using (var reader = new TarReader(File.OpenRead(output)))
        {
            while (await reader.GetNextEntryAsync(cancellationToken: TestContext.Current.CancellationToken) is { } entry)
            {
                names.Add(entry.Name);
            }
        }
        Assert.Equal("cache/", names[0]);
        Assert.Contains("cache/addon-1.0.zip", names);
        Assert.Contains("cache/.hidden", names);
        Assert.Contains("cache/Stalker_GAMMA.git/HEAD", names);
        Assert.Equal(["modpack_maker_list.txt", "modlist.txt"], names[^2..]);
    }

    [Fact]
    public async Task CreateAsync_RefusesToOverwrite()
    {
        WriteFullCache();
        var output = _dir.WriteFile("out.tar", "earlier archive");

        await Assert.ThrowsAsync<OfflineArchiveException>(() => OfflineBackupService.CreateAsync(_profile, output, null, TestContext.Current.CancellationToken));

        Assert.Equal("earlier archive", File.ReadAllText(output));
    }

    [Fact]
    public async Task CreateAsync_RefusesACacheThatCantBeInstalledOffline()
    {
        _dir.WriteFile("cache/addon-1.0.zip");

        await Assert.ThrowsAsync<OfflineArchiveException>(() =>
            OfflineBackupService.CreateAsync(_profile, _dir.Join("out.tar"), null, TestContext.Current.CancellationToken)
        );

        Assert.False(File.Exists(_dir.Join("out.tar")));
    }

    [Fact]
    public async Task CreateAsync_Cancelled_DeletesThePartialFile()
    {
        WriteFullCache();
        var output = _dir.Join("out.tar");
        using var cts = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            OfflineBackupService.CreateAsync(_profile, output, _ => cts.Cancel(), cts.Token)
        );

        Assert.False(File.Exists(output));
        Assert.False(File.Exists(output + ".partial"));
    }

    [Fact]
    public async Task CreateAsync_IntoTheCacheFolder_DoesntPackItself()
    {
        WriteFullCache();
        var output = _dir.Join("cache", "archive.tar");

        await OfflineBackupService.CreateAsync(_profile, output, null, TestContext.Current.CancellationToken);

        await using var reader = new TarReader(File.OpenRead(output));
        while (await reader.GetNextEntryAsync(cancellationToken: TestContext.Current.CancellationToken) is { } entry)
        {
            Assert.DoesNotContain("archive.tar", entry.Name, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("# **GAMMA 0.9.5**\nstuff 1.2.3", "0.9.5")]
    [InlineData("intro 1.0\n# **S.T.A.L.K.E.R. G.A.M.M.A. 0.9.4 Patch Notes**", "0.9.4")]
    [InlineData("# Patch notes\nno version", null)]
    public void ParseGammaVersion(string notes, string? version)
    {
        Assert.Equal(version, OfflineBackupService.ParseGammaVersion(notes));
    }

    [Fact]
    public void GetFileName_HasTheVersionWhenKnown()
    {
        var date = new DateTime(2026, 12, 9);

        Assert.Equal("stalker-gamma-0.9.5-cache.2026-12-09.tar", OfflineBackupService.GetFileName("0.9.5", date));
        Assert.Equal("stalker-gamma-cache.2026-12-09.tar", OfflineBackupService.GetFileName(null, date));
    }
}
