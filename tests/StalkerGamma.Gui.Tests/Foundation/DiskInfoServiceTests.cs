using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class DiskInfoServiceTests : IDisposable
{
    private const string MountInfo = """
        22 1 259:2 / / rw,relatime shared:1 - ext4 /dev/nvme0n1p2 rw
        23 22 0:21 / /proc rw,nosuid shared:5 - proc proc rw
        40 22 259:3 / /home rw,relatime shared:30 - btrfs /dev/nvme0n1p3 rw,subvol=/home
        41 40 8:17 / /home/me/Games rw,relatime shared:31 - xfs /dev/sdb1 rw
        42 22 8:33 / /mnt/big\040disk rw,relatime shared:32 master:7 - ntfs3 /dev/sdc1 rw
        43 40 8:18 / /home/me/Games rw,relatime shared:33 - ext4 /dev/sdb2 rw
        """;

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Theory]
    [InlineData("/home/me/Games/GAMMA/gamma", "/home/me/Games", "ext4", "8:18")]
    [InlineData("/home/me/Games", "/home/me/Games", "ext4", "8:18")]
    [InlineData("/home/me/GamesOld", "/home", "btrfs", "259:3")]
    [InlineData("/opt/gamma", "/", "ext4", "259:2")]
    [InlineData("/mnt/big disk/GAMMA", "/mnt/big disk", "ntfs3", "8:33")]
    public void FindMount_PicksTheLongestMountPointContainingThePath(string path, string mountPoint, string fsType, string device)
    {
        Assert.Equal(new MountInfo(mountPoint, fsType, device), DiskInfoService.FindMount(MountInfo, path));
    }

    [Fact]
    public void ParseLine_RejectsGarbage()
    {
        Assert.Null(DiskInfoService.ParseLine("not a mountinfo line"));
        Assert.Null(DiskInfoService.ParseLine("1 2 3:4 / /x rw -"));
    }

    [Fact]
    public void GetMount_ReadsTheMountInfoFile()
    {
        var mountInfo = _dir.WriteFile("mountinfo", "22 1 259:2 / / rw shared:1 - ext4 /dev/root rw\n");
        var service = new DiskInfoService(mountInfo, TimeProvider.System);

        Assert.Equal(new MountInfo("/", "ext4", "259:2"), service.GetMount(_dir.Join("not", "there", "yet")));
        Assert.Null(service.GetMount("relative/path"));
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(41_446_434_816, "38.6 GB")]
    public void FormatBytes_UsesBinaryUnits(long bytes, string expected)
    {
        Assert.Equal(expected, DiskInfoService.FormatBytes(bytes));
    }

    [Fact]
    public void GetFreeBytes_WalksUpToAFolderThatExists()
    {
        var service = new DiskInfoService();

        Assert.True(service.GetFreeBytes(_dir.Join("a", "b", "c")) > 0);
        Assert.Null(service.GetFreeBytes(""));
    }

    [Fact]
    public async Task DirectorySize_IsSummedAndRememberedForTenMinutes()
    {
        var time = new ManualTime();
        var service = new DiskInfoService("/proc/self/mountinfo", time);
        _dir.WriteFile("gamma/a.bin", new string('x', 100));
        _dir.WriteFile("gamma/sub/b.bin", new string('x', 50));

        Assert.Equal(150, await service.GetDirectorySizeAsync(_dir.Join("gamma"), CancellationToken.None));

        _dir.WriteFile("gamma/c.bin", new string('x', 25));
        time.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(150, await service.GetDirectorySizeAsync(_dir.Join("gamma"), CancellationToken.None));

        time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(175, await service.GetDirectorySizeAsync(_dir.Join("gamma"), CancellationToken.None));
    }

    [Fact]
    public async Task DirectorySize_OfAMissingFolder_IsZero()
    {
        Assert.Equal(0, await new DiskInfoService().GetDirectorySizeAsync(_dir.Join("missing"), CancellationToken.None));
    }

    [Fact]
    public async Task DirectorySize_CanBeCancelled()
    {
        _dir.WriteFile("gamma/a.bin", "x");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new DiskInfoService().GetDirectorySizeAsync(_dir.Join("gamma"), cts.Token)
        );
    }
}
