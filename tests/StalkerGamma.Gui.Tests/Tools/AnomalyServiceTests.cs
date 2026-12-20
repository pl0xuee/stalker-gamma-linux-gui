using System.Security.Cryptography;
using System.Text;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Tools;

public class AnomalyServiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly AnomalyService _service = new();

    public void Dispose() => _dir.Dispose();

    private string Anomaly => _dir.Join("anomaly");

    private static string Md5(string contents) =>
        Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(contents)));

    private static string GitBlobId(string contents)
    {
        var data = Encoding.UTF8.GetBytes(contents);
        return Convert.ToHexStringLower(SHA1.HashData([.. Encoding.ASCII.GetBytes($"blob {data.Length}\0"), .. data]));
    }

    /// <summary>Writes a file inside the fake Anomaly folder and returns its checksum entry.</summary>
    private AnomalyChecksum AddFile(string relativePath, string contents, string? expected = null)
    {
        var path = _dir.WriteFile(Path.Join("anomaly", relativePath), contents);
        return new AnomalyChecksum(expected ?? Md5(contents), relativePath, path);
    }

    [Fact]
    public void Parse_ReadsBinaryAndTextModeLines_WithEitherSeparator()
    {
        var list = AnomalyService.Parse(
            "/games/anomaly",
            [
                "0123456789ABCDEF0123456789abcdef *bin\\AnomalyDX11AVX.exe",
                "fedcba9876543210fedcba9876543210  db/mods/a.db",
                "",
            ]
        );

        Assert.Empty(list.InvalidLines);
        Assert.Equal(2, list.Checksums.Count);
        Assert.Equal("0123456789abcdef0123456789abcdef", list.Checksums[0].Md5);
        Assert.Equal("bin/AnomalyDX11AVX.exe", list.Checksums[0].RelativePath);
        Assert.Equal("/games/anomaly/bin/AnomalyDX11AVX.exe", list.Checksums[0].FullPath);
        Assert.Equal("db/mods/a.db", list.Checksums[1].RelativePath);
    }

    [Fact]
    public void Parse_SkipsLinesThatArentChecksums_AndReportsTheirLineNumbers()
    {
        var list = AnomalyService.Parse(
            "/games/anomaly",
            [
                "0123456789abcdef0123456789abcdef *fsgame.ltx",
                "not a checksum",
                "0123456789abcdef *too_short.db",
                "",
                "0123456789abcdef0123456789abcdeg *not_hex.db",
                "0123456789abcdef0123456789abcdef",
            ]
        );

        Assert.Single(list.Checksums);
        Assert.Equal([2, 3, 5, 6], list.InvalidLines);
    }

    [Fact]
    public async Task CheckFilesAsync_ClassifiesEveryStatus()
    {
        var ok = AddFile("bin/ok.dll", "ok");
        var corrupt = AddFile("db/corrupt.db", "damaged", expected: Md5("original"));
        var missing = new AnomalyChecksum(Md5("gone"), "db/missing.db", _dir.Join("anomaly", "db", "missing.db"));
        var gamma = AddFile("bin/AnomalyDX11AVX.exe", "gamma's build", expected: Md5("anomaly's build"));
        var game = AddFile("fsgame.ltx", "edited by the game", expected: Md5("as shipped"));
        var patches = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["bin/AnomalyDX11AVX.exe"] = GitBlobId("gamma's build"),
        };

        var results = await AnomalyService.CheckFilesAsync([ok, corrupt, missing, gamma, game], patches, null, TestContext.Current.CancellationToken);

        Assert.Equal(
            [ChecksumStatus.Ok, ChecksumStatus.Corrupt, ChecksumStatus.Missing, ChecksumStatus.ChangedByGamma, ChecksumStatus.ChangedByGame],
            results.Select(r => r.Status)
        );
    }

    [Fact]
    public async Task CheckFilesAsync_FileThatMatchesNeitherAnomalyNorGamma_IsCorrupt()
    {
        var file = AddFile("bin/AnomalyDX11AVX.exe", "damaged", expected: Md5("anomaly's build"));
        var patches = new Dictionary<string, string> { ["bin/AnomalyDX11AVX.exe"] = GitBlobId("gamma's build") };

        var results = await AnomalyService.CheckFilesAsync([file], patches, null, TestContext.Current.CancellationToken);

        Assert.Equal(ChecksumStatus.Corrupt, Assert.Single(results).Status);
    }

    [Fact]
    public async Task CheckFilesAsync_ReportsProgressUpToAllFiles()
    {
        var files = Enumerable.Range(0, 5).Select(i => AddFile($"db/{i}.db", $"file {i}")).ToList();
        var reported = new List<double>();

        await AnomalyService.CheckFilesAsync(files, null, f => reported.Add(f), TestContext.Current.CancellationToken);

        Assert.Equal(5, reported.Count);
        Assert.Equal(1.0, reported[^1]);
    }

    [Fact]
    public async Task CheckAsync_CountsAndSortsResults_AndWarnsAboutSkippedLines()
    {
        AddFile("bin/ok.dll", "ok");
        AddFile("db/corrupt.db", "damaged");
        AddFile("fsgame.ltx", "edited");
        _dir.WriteFile(
            Path.Join("anomaly", "tools", "checksums.md5"),
            $"""
            {Md5("ok")} *bin\ok.dll
            {Md5("original")} *db\corrupt.db
            {Md5("gone")} *db\missing.db
            {Md5("as shipped")} *fsgame.ltx
            garbage
            """
        );

        var check = await _service.CheckAsync(Anomaly, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(4, check.Total);
        Assert.Equal(1, check.Ok);
        Assert.Equal(1, check.ChangedByGame);
        Assert.Equal("db/corrupt.db", Assert.Single(check.Corrupt).RelativePath);
        Assert.Equal("db/missing.db", Assert.Single(check.Missing).RelativePath);
        Assert.False(check.Passed);
        Assert.Contains(check.Warnings, w => w.Contains("line 5", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CheckAsync_WithAGammaFolderButNoRepo_WarnsThatGammaFilesShowAsCorrupt()
    {
        AddFile("bin/AnomalyDX11AVX.exe", "gamma's build");
        _dir.WriteFile(Path.Join("anomaly", "tools", "checksums.md5"), $"{Md5("anomaly's build")} *bin\\AnomalyDX11AVX.exe\n");
        Directory.CreateDirectory(_dir.Join("gamma"));

        var check = await _service.CheckAsync(Anomaly, _dir.Join("gamma"), "main", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Single(check.Corrupt);
        Assert.Contains(check.Warnings, w => w.Contains("minimal install", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CheckAsync_WithoutAChecksumList_ExplainsHowToGetItBack()
    {
        Directory.CreateDirectory(Anomaly);

        var e = await Assert.ThrowsAsync<AnomalyChecksumsMissingException>(() => _service.CheckAsync(Anomaly, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("Reinstall Anomaly", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckAsync_WithAnEmptyChecksumList_Throws()
    {
        _dir.WriteFile(Path.Join("anomaly", "tools", "checksums.md5"), "\n\n");

        await Assert.ThrowsAsync<InvalidDataException>(() => _service.CheckAsync(Anomaly, cancellationToken: TestContext.Current.CancellationToken));
    }

    private static AnomalyFileResult Failed(ChecksumStatus status) => new("a", "/a", status);

    private static AnomalyCheckResult Result(
        int total,
        int ok,
        int gamma = 0,
        int game = 0,
        int corrupt = 0,
        int missing = 0,
        int unreadable = 0
    ) =>
        new(
            total,
            ok,
            gamma,
            game,
            Enumerable.Repeat(Failed(ChecksumStatus.Corrupt), corrupt).ToList(),
            Enumerable.Repeat(Failed(ChecksumStatus.Missing), missing).ToList(),
            Enumerable.Repeat(Failed(ChecksumStatus.Unreadable), unreadable).ToList(),
            []
        );

    [Fact]
    public void Summarize_Passed_MentionsChangedFiles()
    {
        Assert.Equal("All 1,234 files OK (12 changed by GAMMA, 1 changed by the game)", AnomalyService.Summarize(Result(1234, 1221, gamma: 12, game: 1)));
        Assert.Equal("All 10 files OK", AnomalyService.Summarize(Result(10, 10)));
    }

    [Fact]
    public void Summarize_Failed_BreaksDownTheFailures()
    {
        Assert.Equal("3 of 1,234 files failed: 2 corrupt, 1 missing", AnomalyService.Summarize(Result(1234, 1231, corrupt: 2, missing: 1)));
    }

    [Fact]
    public void NextStep_DependsOnWhatFailed()
    {
        Assert.Null(AnomalyService.NextStep(Result(1, 1)));
        Assert.StartsWith("The game or another program", AnomalyService.NextStep(Result(2, 1, unreadable: 1)));
        Assert.StartsWith("Close the game and try again. If", AnomalyService.NextStep(Result(3, 1, corrupt: 1, unreadable: 1)));
        Assert.StartsWith("Reinstall Anomaly", AnomalyService.NextStep(Result(2, 1, missing: 1)));
    }
}
