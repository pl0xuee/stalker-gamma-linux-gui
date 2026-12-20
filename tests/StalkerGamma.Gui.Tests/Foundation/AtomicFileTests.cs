using System.Runtime.Versioning;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class AtomicFileTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    // Staging files are named ".<target>.<guid>.tmp" next to the target.
    private string[] StagingFiles() => Directory.GetFiles(_dir.Path, ".*.tmp");

    [Fact]
    public void WriteAllText_CreatesTheFile()
    {
        var path = _dir.Join("settings.json");

        AtomicFile.WriteAllText(path, "{}");

        Assert.Equal("{}", File.ReadAllText(path));
        Assert.Empty(StagingFiles());
    }

    [Fact]
    public void WriteAllText_ReplacesExistingContents()
    {
        var path = _dir.WriteFile("settings.json", "a much longer original body");

        AtomicFile.WriteAllText(path, "short");

        Assert.Equal("short", File.ReadAllText(path));
        Assert.Empty(StagingFiles());
    }

    [Fact]
    public void WriteAllBytes_WritesExactBytes()
    {
        var path = _dir.Join("shortcuts.vdf");
        byte[] bytes = [0x00, 0x73, 0x00, 0x08, 0x08, 0xFF];

        AtomicFile.WriteAllBytes(path, bytes);

        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Empty(StagingFiles());
    }

    [Fact]
    public async Task WriteAllTextAsync_ReplacesExistingContents()
    {
        var path = _dir.WriteFile("modlist.txt", "+old\n");

        await AtomicFile.WriteAllTextAsync(path, "+new\n", TestContext.Current.CancellationToken);

        Assert.Equal("+new\n", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        Assert.Empty(StagingFiles());
    }

    [Fact]
    public async Task WriteAllTextAsync_Cancelled_LeavesOriginalAndNoStagingFile()
    {
        var path = _dir.WriteFile("modlist.txt", "+old\n");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AtomicFile.WriteAllTextAsync(path, "+new\n", cts.Token)
        );

        Assert.Equal("+old\n", File.ReadAllText(path));
        Assert.Empty(StagingFiles());
    }

    [Fact]
    public void WriteAllText_MissingFolder_ThrowsAndCreatesNothing()
    {
        var path = _dir.Join("missing", "settings.json");

        Assert.Throws<DirectoryNotFoundException>(() => AtomicFile.WriteAllText(path, "{}"));

        Assert.False(Directory.Exists(_dir.Join("missing")));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void WriteAllText_KeepsTheTargetsPermissions()
    {
        var path = _dir.WriteFile("settings.json", "{}");
        const UnixFileMode privateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        File.SetUnixFileMode(path, privateMode);

        AtomicFile.WriteAllText(path, "{\"a\":1}");

        Assert.Equal(privateMode, File.GetUnixFileMode(path));
    }

    [Fact]
    public void WriteAllText_ThroughSymlink_UpdatesTargetAndKeepsLink()
    {
        var target = _dir.WriteFile("dotfiles/settings.json", "{}");
        var link = _dir.Join("settings.json");
        File.CreateSymbolicLink(link, target);

        AtomicFile.WriteAllText(link, "{\"a\":1}");

        Assert.Equal(target, new FileInfo(link).LinkTarget);
        Assert.Equal("{\"a\":1}", File.ReadAllText(target));
    }
}
