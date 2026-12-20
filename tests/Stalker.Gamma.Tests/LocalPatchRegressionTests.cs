using System.Text;
using LibGit2Sharp;
using Stalker.Gamma.Services;
using Stalker.Gamma.Utilities;

namespace Stalker.Gamma.Tests;

/// <summary>
/// The security patches this repo keeps on top of upstream (VENDORED.md): a mod archive or git
/// tree must never make the installer touch files outside the install folder.
/// </summary>
public class DirUtilsSymlinkTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Copy_doesnt_follow_a_symlinked_folder()
    {
        _dir.WriteFile("outside/secret.txt", "secret");
        _dir.WriteFile("mod/real/file.txt", "mod");
        Directory.CreateSymbolicLink(_dir.Join("mod", "evil"), _dir.Join("outside"));
        var progress = new List<double>();

        DirUtils.CopyDirectory(_dir.Join("mod"), _dir.Join("install"), onProgress: progress.Add);

        Assert.True(File.Exists(_dir.Join("install", "real", "file.txt")));
        Assert.False(Directory.Exists(_dir.Join("install", "evil")));
        // the symlinked folder isn't counted either, so progress still ends at 100%
        Assert.Equal(1.0, progress.Last());
    }

    [Fact]
    public void Move_leaves_the_target_of_a_symlinked_folder_alone()
    {
        var secret = _dir.WriteFile("outside/secret.txt", "secret");
        _dir.WriteFile("mod/real/file.txt", "mod");
        Directory.CreateSymbolicLink(_dir.Join("mod", "evil"), _dir.Join("outside"));

        DirUtils.CopyDirectory(_dir.Join("mod"), _dir.Join("install"), moveFile: true);

        Assert.True(File.Exists(secret));
    }

    [Fact]
    public void Permissions_arent_changed_through_a_symlinked_folder()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var secret = _dir.WriteFile("outside/secret.txt", "secret");
        const UnixFileMode privateDir =
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        File.SetUnixFileMode(_dir.Join("outside"), privateDir);
        File.SetUnixFileMode(secret, UnixFileMode.UserRead);
        Directory.CreateDirectory(_dir.Join("mod"));
        Directory.CreateSymbolicLink(_dir.Join("mod", "evil"), _dir.Join("outside"));

        DirUtils.NormalizePermissions(_dir.Join("mod"));

        Assert.Equal(privateDir, File.GetUnixFileMode(_dir.Join("outside")));
        Assert.Equal(UnixFileMode.UserRead, File.GetUnixFileMode(secret));
        File.SetUnixFileMode(secret, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}

public class GitServiceExtractTraversalTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Tree_entry_that_climbs_out_of_the_output_folder_is_refused()
    {
        var (repoPath, sha) = CreateRepoWithEntry("..", "escaped.txt");

        var e = await Assert.ThrowsAsync<GitUtilityException>(() =>
            GitService.ExtractAsync(repoPath, _dir.Join("out"), branch: sha)
        );

        Assert.Contains("outside", e.ToString());
        Assert.False(File.Exists(_dir.Join("escaped.txt")));
        // checked before anything is written
        Assert.False(File.Exists(_dir.Join("out", "ok.txt")));
    }

    [Fact]
    public async Task Ordinary_tree_is_extracted()
    {
        var (repoPath, sha) = CreateRepoWithEntry("sub", "file.txt");

        await GitService.ExtractAsync(repoPath, _dir.Join("out"), branch: sha);

        Assert.Equal("payload", File.ReadAllText(_dir.Join("out", "sub", "file.txt")));
        Assert.Equal("ok", File.ReadAllText(_dir.Join("out", "ok.txt")));
    }

    /// <summary>
    /// A commit whose root holds ok.txt and a folder named <paramref name="folderName"/> with
    /// <paramref name="fileName"/> in it. The root tree is written as raw bytes because libgit2
    /// refuses to build a tree with a ".." entry, but a hostile remote can still send one.
    /// </summary>
    private (string RepoPath, string Sha) CreateRepoWithEntry(string folderName, string fileName)
    {
        var repoPath = _dir.Join("repo.git");
        Repository.Init(repoPath, isBare: true);
        using var repo = new Repository(repoPath);
        Blob Blob(string text) =>
            repo.ObjectDatabase.CreateBlob(new MemoryStream(Encoding.UTF8.GetBytes(text)));

        var inner = new TreeDefinition();
        inner.Add(fileName, Blob("payload"), Mode.NonExecutableFile);
        var innerTree = repo.ObjectDatabase.CreateTree(inner);
        var ok = Blob("ok");

        using var raw = new MemoryStream();
        void Entry(string mode, string name, ObjectId id)
        {
            raw.Write(Encoding.ASCII.GetBytes($"{mode} {name}\0"));
            raw.Write(id.RawId);
        }
        // entries in name order, as git writes them
        if (string.CompareOrdinal(folderName, "ok.txt") < 0)
        {
            Entry("40000", folderName, innerTree.Id);
            Entry("100644", "ok.txt", ok.Id);
        }
        else
        {
            Entry("100644", "ok.txt", ok.Id);
            Entry("40000", folderName, innerTree.Id);
        }
        var root = repo.ObjectDatabase.Write<Tree>(raw.ToArray());

        var signature = new Signature("test", "test@example.com", DateTimeOffset.UnixEpoch);
        var commit = repo.ObjectDatabase.CreateCommit(
            signature,
            signature,
            "hostile",
            repo.Lookup<Tree>(root),
            [],
            false
        );
        return (repoPath, commit.Sha);
    }
}
