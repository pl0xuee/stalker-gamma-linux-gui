using Stalker.Gamma.Models;
using StalkerGamma.Gui.Services.Maintenance;

namespace StalkerGamma.Gui.Tests.Tools;

public class CachePruneServiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly CachePruneService _service = new();

    public void Dispose() => _dir.Dispose();

    private string Downloads => _dir.Join("gamma", "downloads");

    private sealed record FakeRecord(string Name, string ArchiveName, string DownloadPath) : IDownloadableRecord
    {
        public bool Downloaded => true;

        public Task DownloadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task ExtractAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private FakeRecord Record(string archive) => new(archive, archive, Path.Join(Downloads, archive));

    private static IEnumerable<IDownloadableRecord> NoGrouping(IList<IDownloadableRecord> records) => records;

    [Fact]
    public void SelectOutdated_ListsOnlyArchivesNoRecordUses()
    {
        _dir.WriteFile("gamma/downloads/current-2.0.zip", "used");
        _dir.WriteFile("gamma/downloads/old-1.0.zip", "outdated");
        _dir.WriteFile("gamma/downloads/older-0.9.7z", "outdated too");

        var outdated = CachePruneService.SelectOutdated(Downloads, [Record("current-2.0.zip")], NoGrouping);

        Assert.Equal(["old-1.0.zip", "older-0.9.7z"], outdated.Select(a => a.Name));
        Assert.Equal("outdated".Length, outdated[0].SizeBytes);
    }

    [Fact]
    public void SelectOutdated_NeverChoosesTheInstallsOwnArchives_AppliedCommitRecordsOrFolders()
    {
        _dir.WriteFile("gamma/downloads/Anomaly-1.5.3-Full.2.7z");
        _dir.WriteFile("gamma/downloads/Anomaly-1.5.3-Full.mt-mx5.7z");
        _dir.WriteFile("gamma/downloads/ModOrganizer.2.4.4.7z");
        _dir.WriteFile("gamma/downloads/ModOrganizer.2.5.2.7z");
        _dir.WriteFile("gamma/downloads/Stalker_GAMMA.applied-commit");
        _dir.WriteFile("gamma/downloads/gamma_large_files_v2.APPLIED-COMMIT");
        _dir.WriteFile("gamma/downloads/Stalker_GAMMA.git/HEAD");
        _dir.WriteFile("gamma/downloads/stale.zip");

        var outdated = CachePruneService.SelectOutdated(Downloads, [], NoGrouping);

        Assert.Equal(["stale.zip"], outdated.Select(a => a.Name));
    }

    [Fact]
    public void SelectOutdated_ComparesNamesByCase()
    {
        _dir.WriteFile("gamma/downloads/Addon.zip");

        var outdated = CachePruneService.SelectOutdated(Downloads, [Record("addon.zip")], NoGrouping);

        Assert.Equal(["Addon.zip"], outdated.Select(a => a.Name));
    }

    [Fact]
    public void SelectOutdated_UsesTheGroupedDownloadNames()
    {
        _dir.WriteFile("gamma/downloads/main.zip");
        _dir.WriteFile("gamma/downloads/main_2.zip");
        var records = new IDownloadableRecord[] { Record("main.zip"), Record("main.zip") };

        var outdated = CachePruneService.SelectOutdated(
            Downloads,
            records,
            r => [r[0], new FakeRecord("second", "main.zip", Path.Join(Downloads, "main_2.zip"))]
        );

        Assert.Empty(outdated);
    }

    [Fact]
    public void SelectOutdated_RefusesWhenARecordHasNoArchiveName()
    {
        _dir.WriteFile("gamma/downloads/old.zip");

        var e = Assert.Throws<PruneException>(() =>
            CachePruneService.SelectOutdated(Downloads, [Record("a.zip"), new FakeRecord("Mystery Addon", " ", "")], NoGrouping)
        );

        Assert.Contains("Mystery Addon", e.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(_dir.Join("gamma", "downloads", "old.zip")));
    }

    [Fact]
    public void SelectOutdated_WithoutADownloadsFolder_FindsNothing()
    {
        Assert.Empty(CachePruneService.SelectOutdated(Downloads, [Record("a.zip")], NoGrouping));
    }

    [Fact]
    public async Task DeleteAsync_DeletesAndCountsFreedBytes_SkippingKeptAndMissingArchives()
    {
        var stale = _dir.WriteFile("gamma/downloads/stale.zip", "12345");
        var kept = _dir.WriteFile("gamma/downloads/Anomaly-1.5.3-Full.2.7z", "anomaly");
        var archives = new[]
        {
            new OutdatedArchive(stale, "stale.zip", 5, DateTime.Now),
            new OutdatedArchive(kept, "Anomaly-1.5.3-Full.2.7z", 7, DateTime.Now),
            new OutdatedArchive(_dir.Join("gone.zip"), "gone.zip", 3, DateTime.Now),
        };

        var result = await _service.DeleteAsync(archives, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.Deleted);
        Assert.Equal(5, result.FreedBytes);
        Assert.Empty(result.Failed);
        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(kept));
    }

    [Theory]
    [InlineData("Anomaly-1.5.3-Full.2.7z", true)]
    [InlineData("Anomaly-1.5.3-Full.mt-mx5.7z", true)]
    [InlineData("ModOrganizer.2.4.4.7z", true)]
    [InlineData("ModOrganizer.2.5.2.7z", true)]
    [InlineData("ModOrganizer Theme.zip", false)]
    [InlineData("addon.7z", false)]
    public void IsKept(string name, bool kept)
    {
        Assert.Equal(kept, CachePruneService.IsKept(name));
    }
}
