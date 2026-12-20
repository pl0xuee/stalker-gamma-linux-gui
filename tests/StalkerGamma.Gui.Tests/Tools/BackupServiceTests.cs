using System.IO.Compression;
using System.Text.Json;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Maintenance;

namespace StalkerGamma.Gui.Tests.Tools;

public class BackupServiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ManualTime _time = new();
    private readonly CliProfile _profile;
    private int _keep = 10;

    public BackupServiceTests()
    {
        _profile = new CliProfile
        {
            ProfileName = "Gamma",
            Anomaly = _dir.Join("games", "anomaly"),
            Gamma = _dir.Join("games", "gamma"),
            Cache = _dir.Join("games", "cache"),
            Mo2Profile = "G.A.M.M.A",
        };
    }

    public void Dispose() => _dir.Dispose();

    private BackupService Service(string? folder = null, string? commit = "1a2b3c4") =>
        new(() => folder, () => _keep, _ => commit, _time);

    private void WritePlayerData()
    {
        _dir.WriteFile("games/anomaly/appdata/savedgames/quicksave_1.scop", "save 1");
        _dir.WriteFile("games/anomaly/appdata/savedgames/quicksave_1.scoc", "save 1 info");
        _dir.WriteFile("games/anomaly/appdata/savedgames/autosave.scop", "autosave");
        _dir.WriteFile("games/anomaly/appdata/user.ltx", "rs_screenmode fullscreen");
        _dir.WriteFile("games/gamma/overwrite/appdata/savedgames/mo2save.scop", "mo2 save");
        _dir.WriteFile("games/gamma/overwrite/gamedata/configs/axr_options.ltx", "mcm settings");
        _dir.WriteFile("games/gamma/profiles/G.A.M.M.A/modlist.txt", "+Mod A\n");
        _dir.WriteFile("games/gamma/mods/Mod A/gamedata/big.db", "not player data");
    }

    [Fact]
    public void GetBackupFolder_DefaultsToBackupsNextToTheGammaFolder()
    {
        Assert.Equal(_dir.Join("games", "backups"), Service().GetBackupFolder(_profile));
        Assert.Equal(_dir.Join("elsewhere"), Service(folder: _dir.Join("elsewhere")).GetBackupFolder(_profile));
    }

    [Fact]
    public async Task CreateAsync_ZipsThePlayerDataWithAManifest()
    {
        WritePlayerData();
        _time.Now = new DateTimeOffset(2026, 12, 19, 14, 30, 0, TimeSpan.Zero);
        var service = Service();

        var backup = await service.CreateAsync(_profile, BackupService.ManualReason, null, TestContext.Current.CancellationToken);

        Assert.Equal($"GAMMA-{_time.Now.ToLocalTime():yyyy-MM-dd_HHmm}-1a2b3c4.zip", Path.GetFileName(backup.Path));
        Assert.Equal(3, backup.SaveCount);
        Assert.Equal("1a2b3c4", backup.GammaCommit);
        Assert.False(File.Exists(backup.Path + ".partial"));
        using var zip = ZipFile.OpenRead(backup.Path);
        Assert.Equal(
            [
                "anomaly/appdata/savedgames/autosave.scop",
                "anomaly/appdata/savedgames/quicksave_1.scoc",
                "anomaly/appdata/savedgames/quicksave_1.scop",
                "anomaly/appdata/user.ltx",
                "gamma/overwrite/appdata/savedgames/mo2save.scop",
                "gamma/overwrite/gamedata/configs/axr_options.ltx",
                "gamma/profiles/G.A.M.M.A/modlist.txt",
                BackupService.ManifestName,
            ],
            zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal)
        );
        var manifest = BackupService.ReadManifest(backup.Path)!;
        Assert.Equal("Manual", manifest.Reason);
        Assert.Equal("Gamma", manifest.Profile);
        Assert.Equal(3, manifest.SaveCount);
        Assert.Equal(7, manifest.Files.Count);
    }

    [Fact]
    public async Task CreateAsync_WritesTheManifestKeysInCamelCase()
    {
        WritePlayerData();
        var backup = await Service().CreateAsync(_profile, BackupService.BeforeUpdateReason, null, TestContext.Current.CancellationToken);

        using var zip = ZipFile.OpenRead(backup.Path);
        using var stream = zip.GetEntry(BackupService.ManifestName)!.Open();
        var root = JsonDocument.Parse(stream).RootElement;

        foreach (var key in new[] { "created", "reason", "gammaCommit", "profile", "saveCount", "files" })
        {
            Assert.True(root.TryGetProperty(key, out _), key);
        }
    }

    [Fact]
    public async Task ListAsync_IsNewestFirst_AndOnlyHasThisInstallsBackups()
    {
        WritePlayerData();
        var service = Service();
        var first = await service.CreateAsync(_profile, BackupService.ManualReason, null, TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromHours(1));
        var second = await service.CreateAsync(_profile, BackupService.BeforeUpdateReason, null, TestContext.Current.CancellationToken);
        var other = new CliProfile { Anomaly = _profile.Anomaly, Gamma = _dir.Join("games", "gamma2"), Mo2Profile = "G.A.M.M.A" };
        Directory.CreateDirectory(other.Gamma);
        await service.CreateAsync(other, BackupService.ManualReason, null, TestContext.Current.CancellationToken);
        File.WriteAllText(Path.Join(service.GetBackupFolder(_profile), "not-a-backup.zip"), "junk");

        var list = await service.ListAsync(_profile, TestContext.Current.CancellationToken);

        Assert.Equal([second.Path, first.Path], list.Select(b => b.Path));
        Assert.Equal(BackupService.BeforeUpdateReason, list[0].Reason);
    }

    [Fact]
    public async Task CreateAsync_InTheSameMinute_PicksAFreeName()
    {
        WritePlayerData();
        var service = Service(commit: null);

        var first = await service.CreateAsync(_profile, BackupService.ManualReason, null, TestContext.Current.CancellationToken);
        var second = await service.CreateAsync(_profile, BackupService.ManualReason, null, TestContext.Current.CancellationToken);

        Assert.EndsWith(".zip", first.Path, StringComparison.Ordinal);
        Assert.Equal(Path.GetFileNameWithoutExtension(first.Path) + "-2.zip", Path.GetFileName(second.Path));
    }

    [Fact]
    public async Task CreateAsync_KeepsOnlyTheNewestBackups()
    {
        WritePlayerData();
        _keep = 2;
        var service = Service();
        var made = new List<BackupInfo>();
        for (var i = 0; i < 4; i++)
        {
            made.Add(await service.CreateAsync(_profile, BackupService.ManualReason, null, TestContext.Current.CancellationToken));
            _time.Advance(TimeSpan.FromMinutes(5));
        }

        var list = await service.ListAsync(_profile, TestContext.Current.CancellationToken);

        Assert.Equal([made[3].Path, made[2].Path], list.Select(b => b.Path));
        Assert.False(File.Exists(made[0].Path));
    }

    [Fact]
    public async Task RestoreAsync_PutsFilesBack_AfterBackingUpTheCurrentOnes()
    {
        WritePlayerData();
        var service = Service();
        var backup = await service.CreateAsync(_profile, BackupService.ManualReason, null, TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromHours(1));
        File.WriteAllText(_dir.Join("games", "anomaly", "appdata", "user.ltx"), "changed since");
        File.Delete(_dir.Join("games", "anomaly", "appdata", "savedgames", "quicksave_1.scop"));
        _dir.WriteFile("games/anomaly/appdata/savedgames/newer.scop", "made after the backup");

        await service.RestoreAsync(_profile, backup, TestContext.Current.CancellationToken);

        Assert.Equal("rs_screenmode fullscreen", File.ReadAllText(_dir.Join("games", "anomaly", "appdata", "user.ltx")));
        Assert.Equal("save 1", File.ReadAllText(_dir.Join("games", "anomaly", "appdata", "savedgames", "quicksave_1.scop")));
        Assert.True(File.Exists(_dir.Join("games", "anomaly", "appdata", "savedgames", "newer.scop")));
        var list = await service.ListAsync(_profile, TestContext.Current.CancellationToken);
        Assert.Equal(BackupService.BeforeRestoreReason, list[0].Reason);
        using var before = ZipFile.OpenRead(list[0].Path);
        Assert.NotNull(before.GetEntry("anomaly/appdata/savedgames/newer.scop"));
        Assert.Empty(Directory.GetFiles(_dir.Join("games", "anomaly", "appdata"), "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task RestoreAsync_KeepsTheBackupBeingRestored_WhenRotationWouldDeleteIt()
    {
        WritePlayerData();
        _keep = 1;
        var service = Service();
        var backup = await service.CreateAsync(_profile, BackupService.ManualReason, null, TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromHours(1));

        await service.RestoreAsync(_profile, backup, TestContext.Current.CancellationToken);

        Assert.True(File.Exists(backup.Path));
    }

    [Theory]
    [InlineData("anomaly/../../escaped.txt")]
    [InlineData("gamma/../outside.txt")]
    [InlineData("elsewhere/file.txt")]
    public async Task RestoreAsync_RejectsFilesOutsideTheirFolder_BeforeWritingAnything(string entryName)
    {
        WritePlayerData();
        var service = Service();
        var folder = service.GetBackupFolder(_profile);
        Directory.CreateDirectory(folder);
        var path = Path.Join(folder, "evil.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("anomaly/appdata/user.ltx").Open()))
            {
                writer.Write("overwritten");
            }
            using (var writer = new StreamWriter(zip.CreateEntry(entryName).Open()))
            {
                writer.Write("escaped");
            }
            using (var writer = new StreamWriter(zip.CreateEntry(BackupService.ManifestName).Open()))
            {
                writer.Write("{}");
            }
        }
        var info = new BackupInfo(path, _time.GetUtcNow(), new FileInfo(path).Length, "Manual", null, 0);

        await Assert.ThrowsAsync<InvalidDataException>(() => service.RestoreAsync(_profile, info, TestContext.Current.CancellationToken));

        Assert.Equal("rs_screenmode fullscreen", File.ReadAllText(_dir.Join("games", "anomaly", "appdata", "user.ltx")));
        Assert.False(File.Exists(_dir.Join("escaped.txt")));
        Assert.False(File.Exists(_dir.Join("games", "outside.txt")));
        Assert.Empty(await service.ListAsync(_profile, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RestoreAsync_RejectsZipsWithoutAManifest()
    {
        var path = _dir.Join("plain.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            zip.CreateEntry("anomaly/appdata/user.ltx");
        }
        var info = new BackupInfo(path, _time.GetUtcNow(), 0, "Manual", null, 0);

        await Assert.ThrowsAsync<InvalidDataException>(() => Service().RestoreAsync(_profile, info, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CreateAsync_Cancelled_LeavesNoFiles()
    {
        WritePlayerData();
        var service = Service();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CreateAsync(_profile, BackupService.ManualReason, null, cts.Token));

        var folder = service.GetBackupFolder(_profile);
        Assert.True(!Directory.Exists(folder) || Directory.GetFiles(folder).Length == 0);
    }

    [Fact]
    public void CountSaves_CountsEachSaveOnce()
    {
        Assert.Equal(
            2,
            BackupService.CountSaves(
                [
                    "anomaly/appdata/savedgames/a.scop",
                    "anomaly/appdata/savedgames/a.scoc",
                    "gamma/overwrite/appdata/savedgames/b.SCOP",
                    "anomaly/appdata/savedgames/b.dds",
                    "anomaly/appdata/user.ltx",
                ]
            )
        );
    }
}
