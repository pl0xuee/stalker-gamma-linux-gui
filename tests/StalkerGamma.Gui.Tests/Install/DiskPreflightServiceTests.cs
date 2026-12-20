using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Install;

namespace StalkerGamma.Gui.Tests.Install;

public sealed class DiskPreflightServiceTests
{
    private const long GB = 1024L * 1024 * 1024;

    private static readonly MountInfo Home = new("/home", "ext4", "259:3");
    private static readonly MountInfo Games = new("/mnt/games", "xfs", "8:17");

    [Fact]
    public void GroupByDisk_AddsUpFoldersThatShareADisk()
    {
        var needs = DiskPreflightService.Estimate(
            new InstallFolders("/home/me/GAMMA/anomaly", "/home/me/GAMMA/gamma", "/mnt/games/cache"),
            minimal: false,
            _ => 0
        );

        var disks = DiskPreflightService.GroupByDisk(
            needs,
            path => path.StartsWith("/mnt/games", StringComparison.Ordinal) ? Games : Home,
            path => path.StartsWith("/mnt/games", StringComparison.Ordinal) ? 500 * GB : 50 * GB
        );

        Assert.Equal(2, disks.Count);
        var home = Assert.Single(disks, d => d.MountPoint == "/home");
        Assert.Equal(DiskPreflightService.AnomalyBytes + DiskPreflightService.GammaBytes, home.RequiredBytes);
        Assert.Equal(["Anomaly", "GAMMA"], home.Labels);
        Assert.True(home.IsShort);
        var games = Assert.Single(disks, d => d.MountPoint == "/mnt/games");
        Assert.Equal(DiskPreflightService.CacheBytes, games.RequiredBytes);
        Assert.False(games.IsShort);
    }

    [Fact]
    public void GroupByDisk_KeepsFoldersOnUnknownDisksApart()
    {
        var needs = DiskPreflightService.Estimate(DiskFolders(), minimal: true, _ => 0);

        var disks = DiskPreflightService.GroupByDisk(needs, _ => null, _ => null);

        Assert.Equal(3, disks.Count);
        Assert.All(disks, d => Assert.False(d.IsShort));
    }

    [Fact]
    public void Shortfall_IsTheDiskWithTheBiggestGap()
    {
        var result = new DiskPreflightResult(
            [],
            [
                new DiskNeed("/", "ext4", 20 * GB, 15 * GB, ["Anomaly"]),
                new DiskNeed("/home", "ext4", 100 * GB, 10 * GB, ["GAMMA"]),
                new DiskNeed("/mnt", "xfs", 10 * GB, 900 * GB, ["Cache"]),
            ],
            []
        );

        Assert.Equal("/home", result.Shortfall?.MountPoint);
        Assert.Null(new DiskPreflightResult([], [result.Disks[2]], []).Shortfall);
    }

    [Fact]
    public void Estimate_SubtractsWhatIsAlreadyThere()
    {
        var folders = DiskFolders();
        var existing = new Dictionary<string, long>
        {
            [folders.Anomaly] = 100 * GB,
            [folders.Cache] = 5 * GB,
        };

        var needs = DiskPreflightService.Estimate(folders, minimal: false, p => existing.GetValueOrDefault(p));

        Assert.Equal(0, needs.Single(n => n.Label == "Anomaly").Bytes);
        Assert.Equal(DiskPreflightService.GammaBytes, needs.Single(n => n.Label == "GAMMA").Bytes);
        Assert.Equal(DiskPreflightService.CacheBytes - 5 * GB, needs.Single(n => n.Label == "Cache").Bytes);
    }

    [Fact]
    public void Estimate_MinimalNeedsLessCache()
    {
        Assert.True(DiskPreflightService.EstimateTotal(minimal: true) < DiskPreflightService.EstimateTotal(minimal: false));
        var needs = DiskPreflightService.Estimate(DiskFolders(), minimal: true, _ => 0);
        Assert.Equal(DiskPreflightService.MinimalCachePeakBytes, needs.Single(n => n.Label == "Cache").Bytes);
    }

    [Fact]
    public void FindOverlaps_AcceptsFoldersSideBySide()
    {
        Assert.Empty(DiskPreflightService.FindOverlaps(DiskFolders()));
        Assert.Empty(DiskPreflightService.FindOverlaps(new InstallFolders("/a/gamma2", "/a/gamma", "/a/gamma-cache")));
    }

    [Fact]
    public void FindOverlaps_FindsTheSameFolderTwice()
    {
        var problems = DiskPreflightService.FindOverlaps(new InstallFolders("/g/anomaly", "/g/gamma/", "/g/gamma"));

        Assert.Equal(["The GAMMA and cache folders are the same folder. Each needs its own."], problems);
    }

    [Fact]
    public void FindOverlaps_FindsNestedFoldersEitherWay()
    {
        Assert.Equal(
            ["The cache folder is inside the GAMMA folder. Keep the three folders side by side."],
            DiskPreflightService.FindOverlaps(new InstallFolders("/g/anomaly", "/g/gamma", "/g/gamma/cache"))
        );
        Assert.Equal(
            ["The Anomaly folder is inside the GAMMA folder. Keep the three folders side by side."],
            DiskPreflightService.FindOverlaps(new InstallFolders("/g/gamma/anomaly", "/g/gamma", "/g/cache"))
        );
    }

    [Fact]
    public void FindOverlaps_FindsFoldersInsideTheRoot()
    {
        var problems = DiskPreflightService.FindOverlaps(new InstallFolders("/", "/gamma", "/cache"));

        Assert.Equal(2, problems.Count);
    }

    [Theory]
    [InlineData("ntfs", "an NTFS")]
    [InlineData("ntfs3", "an NTFS")]
    [InlineData("fuseblk", "an NTFS")]
    [InlineData("exfat", "an exFAT")]
    [InlineData("vfat", "a FAT32")]
    public void FilesystemWarning_WarnsAboutWindowsDrives(string fsType, string name)
    {
        var warning = DiskPreflightService.FilesystemWarning(new MountInfo("/mnt/windows", fsType, "8:1"));

        Assert.NotNull(warning);
        Assert.StartsWith($"/mnt/windows is {name} drive.", warning, StringComparison.Ordinal);
        Assert.Contains("Linux drive", warning, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ext4")]
    [InlineData("btrfs")]
    [InlineData("xfs")]
    public void FilesystemWarning_AcceptsLinuxDrives(string fsType)
    {
        Assert.Null(DiskPreflightService.FilesystemWarning(new MountInfo("/", fsType, "8:1")));
    }

    [Fact]
    public void Validate_RejectsRelativePaths()
    {
        var p = new CliProfile { Anomaly = "gamma/anomaly", Gamma = "/g/gamma", Cache = "" };

        var problem = Assert.Single(DiskPreflightService.Validate(p));

        Assert.Equal("Anomaly, Cache must be a full folder path, starting with /. Fix it in Settings.", problem);
    }

    [Fact]
    public void Validate_RejectsBadMo2ProfileNames()
    {
        var p = new CliProfile { Anomaly = "/g/anomaly", Gamma = "/g/gamma", Cache = "/g/cache", Mo2Profile = "a/b" };

        Assert.Contains("Mod Organizer profile name", Assert.Single(DiskPreflightService.Validate(p)), StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_AcceptsAGoodProfile()
    {
        var p = new CliProfile { Anomaly = "/g/anomaly", Gamma = "/g/gamma", Cache = "/g/cache" };

        Assert.Empty(DiskPreflightService.Validate(p));
    }

    [Fact]
    public void Under_PutsTheThreeFoldersSideBySide()
    {
        Assert.Equal(
            new InstallFolders("/home/me/Games/GAMMA/anomaly", "/home/me/Games/GAMMA/gamma", "/home/me/Games/GAMMA/cache"),
            InstallFolders.Under("/home/me/Games/GAMMA/")
        );
    }

    [Fact]
    public void DescribeShortfall_SaysWhatIsFreeAndWhatIsNeeded()
    {
        var text = DiskPreflightService.DescribeShortfall(new DiskNeed("/mnt/x", "ext4", 138 * GB, 80 * GB, ["GAMMA"]));

        Assert.Equal("Only 80.0 GB free on /mnt/x; GAMMA needs about 140 GB there.", text);
    }

    private static InstallFolders DiskFolders() => InstallFolders.Under("/home/me/Games/GAMMA");
}
