using System.Formats.Tar;
using System.Text;
using LibSevenZip;
using StalkerGamma.Gui.Services.Install;

namespace StalkerGamma.Gui.Tests.Install;

public sealed class OfflineArchiveServiceTests : IDisposable
{
    private static readonly DateTimeOffset Archived = new(2026, 12, 1, 10, 30, 0, TimeSpan.Zero);

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void IsUpToDate_NeedsTheSameSizeAndTime()
    {
        var path = _dir.WriteFile("cache/a.7z", "abc");
        var mtime = new DateTime(2026, 12, 1, 10, 30, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, mtime);

        Assert.True(OfflineArchiveService.IsUpToDate(3, mtime, path));
        Assert.True(OfflineArchiveService.IsUpToDate(3, mtime.AddSeconds(1), path));
        Assert.False(OfflineArchiveService.IsUpToDate(4, mtime, path));
        Assert.False(OfflineArchiveService.IsUpToDate(3, mtime.AddSeconds(5), path));
        Assert.False(OfflineArchiveService.IsUpToDate(null, mtime, path));
        Assert.False(OfflineArchiveService.IsUpToDate(3, null, path));
        Assert.False(OfflineArchiveService.IsUpToDate(3, mtime, _dir.Join("cache", "missing.7z")));
    }

    [Fact]
    public async Task ExtractAsync_UnpacksTheCacheAndTheTopLevelLists()
    {
        RequireSevenZip();
        var archive = WriteTar(
            "offline.tar",
            ("./cache/a.7z", "first archive"),
            ("./cache/sub/b.zip", "second"),
            ("./cache/addon/modlist.txt", "an addon's own list"),
            ("./cache/._a.7z", "macOS metadata"),
            ("./modpack_maker_list.txt", "maker list"),
            ("./modlist.txt", "mod list")
        );
        var cache = _dir.Join("cache");
        var lists = _dir.Join("gamma", OfflineArchiveService.ListsFolderName);

        var result = await new OfflineArchiveService().ExtractAsync(archive, cache, lists, null, TestContext.Current.CancellationToken);

        Assert.Equal(3, result.Extracted);
        Assert.Equal(0, result.Skipped);
        Assert.Equal("first archive", File.ReadAllText(Path.Join(cache, "a.7z")));
        Assert.Equal("second", File.ReadAllText(Path.Join(cache, "sub", "b.zip")));
        Assert.Equal("an addon's own list", File.ReadAllText(Path.Join(cache, "addon", "modlist.txt")));
        Assert.False(File.Exists(Path.Join(cache, "._a.7z")));
        Assert.Equal(Path.Join(lists, "modpack_maker_list.txt"), result.ModPackMakerListPath);
        Assert.Equal(Path.Join(lists, "modlist.txt"), result.ModListPath);
        Assert.Equal("maker list", File.ReadAllText(result.ModPackMakerListPath!));
        Assert.Equal("mod list", File.ReadAllText(result.ModListPath!));
        Assert.False(File.Exists(Path.Join(cache, "modlist.txt")));
    }

    [Fact]
    public async Task ExtractAsync_SkipsFilesAlreadyUnpacked()
    {
        RequireSevenZip();
        var archive = WriteTar(
            "offline.tar",
            ("cache/a.7z", "first archive"),
            ("cache/b.7z", "second archive"),
            ("modpack_maker_list.txt", "maker list"),
            ("modlist.txt", "mod list")
        );
        var cache = _dir.Join("cache");
        var lists = _dir.Join("lists");
        var service = new OfflineArchiveService();
        var ct = TestContext.Current.CancellationToken;
        await service.ExtractAsync(archive, cache, lists, null, ct);
        File.WriteAllText(Path.Join(cache, "b.7z"), "changed");

        var again = await service.ExtractAsync(archive, cache, lists, null, ct);

        Assert.Equal(1, again.Skipped);
        Assert.Equal(1, again.Extracted);
        Assert.Equal("second archive", File.ReadAllText(Path.Join(cache, "b.7z")));
    }

    [Fact]
    public async Task ExtractAsync_RejectsAnArchiveWithoutCacheFiles()
    {
        RequireSevenZip();
        var archive = WriteTar("lists-only.tar", ("modpack_maker_list.txt", "maker list"), ("modlist.txt", "mod list"));

        var e = await Assert.ThrowsAsync<OfflineArchiveException>(() =>
            new OfflineArchiveService().ExtractAsync(archive, _dir.Join("cache"), _dir.Join("lists"), null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("lists-only.tar has no cache files in it. Pick the archive made with the offline install guide.", e.Message);
    }

    [Fact]
    public async Task ExtractAsync_SaysWhenTheArchiveIsGone()
    {
        var missing = _dir.Join("gone.tar");

        var e = await Assert.ThrowsAsync<OfflineArchiveException>(() =>
            new OfflineArchiveService().ExtractAsync(missing, _dir.Join("cache"), _dir.Join("lists"), null, TestContext.Current.CancellationToken)
        );

        Assert.Equal($"The offline archive {missing} doesn't exist anymore.", e.Message);
    }

    [Fact]
    public void DeleteLists_RemovesTheListsFolder()
    {
        var gamma = _dir.Join("gamma");
        _dir.WriteFile(Path.Join("gamma", OfflineArchiveService.ListsFolderName, "modlist.txt"), "mod list");

        Assert.True(OfflineArchiveService.DeleteLists(gamma));
        Assert.False(Directory.Exists(OfflineArchiveService.ListsDirFor(gamma)));
        Assert.True(OfflineArchiveService.DeleteLists(gamma));
    }

    private string WriteTar(string name, params (string Path, string Contents)[] files)
    {
        var path = _dir.Join(name);
        using var stream = File.Create(path);
        using var writer = new TarWriter(stream, TarEntryFormat.Pax);
        foreach (var (entryPath, contents) in files)
        {
            writer.WriteEntry(
                new PaxTarEntry(TarEntryType.RegularFile, entryPath)
                {
                    DataStream = new MemoryStream(Encoding.UTF8.GetBytes(contents)),
                    ModificationTime = Archived,
                }
            );
        }
        return path;
    }

    private static void RequireSevenZip()
    {
        try
        {
            SevenZipLibrary.Load();
        }
        catch (Exception e)
        {
            Assert.Skip($"7-Zip can't be loaded here: {e.Message}");
        }
    }
}
