using System.Security.Cryptography;
using System.Text;
using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services.Maintenance;
using StalkerGamma.Gui.Utilities;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Tests.Tools;

public class GammaHealthServiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly GammaHealthService _service = new();
    private readonly CliProfile _profile;

    public GammaHealthServiceTests()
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

    private static string Md5(string contents) =>
        Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(contents)));

    /// <summary>A healthy install: both mods installed, the cache intact and the ini pointing at Anomaly.</summary>
    private void WriteHealthyInstall()
    {
        _dir.WriteFile("gamma/profiles/G.A.M.M.A/modlist.txt", "+Mod A\n+Mod B\n-Disabled Mod\n+Weapons_separator\n*Unmanaged: DLC\n");
        Directory.CreateDirectory(_dir.Join("gamma", "mods", "Mod A"));
        Directory.CreateDirectory(_dir.Join("gamma", "mods", "Mod B"));
        _dir.WriteFile("gamma/downloads/a-1.0.zip", "archive a");
        _dir.WriteFile(
            "gamma/profiles/G.A.M.M.A/modpack_maker_list.txt",
            $"https://www.moddb.com/a\t0\t\tMod A\thttps://www.moddb.com/mods/a\ta-1.0.zip\t{Md5("archive a")}\n"
                + $"https://www.moddb.com/b\t0\t\tMod B\thttps://www.moddb.com/mods/b\tb-2.0.zip\t{Md5("archive b")}\n"
                + "https://github.com/x/y/archive/main.zip\t0\t\tGitHub Mod\thttps://github.com/x/y\tmain.zip\t\n"
        );
        _dir.WriteFile("gamma/ModOrganizer.exe");
        _dir.WriteFile($"anomaly/bin/{GammaHealthService.AnomalyExe}");
        _dir.WriteFile(
            "gamma/ModOrganizer.ini",
            $"[General]\ngameName=STALKER Anomaly\ngamePath=@ByteArray({ModOrganizerIni.ToWineZPath(_profile.Anomaly)})\n"
        );
    }

    [Fact]
    public async Task CheckAsync_HealthyInstall_HasNoProblems()
    {
        WriteHealthyInstall();

        var report = await _service.CheckAsync(_profile, null, TestContext.Current.CancellationToken);

        Assert.True(report.Healthy, string.Join("; ", report.Warnings));
        Assert.Equal(2, report.EnabledMods);
        Assert.Equal(1, report.ArchivesChecked);
        Assert.Equal(1, report.ArchivesNotCached);
        Assert.Empty(report.Warnings);
    }

    [Fact]
    public async Task CheckAsync_FindsEnabledModsWithoutAFolder_SkippingSeparatorsAndDisabledMods()
    {
        WriteHealthyInstall();
        Directory.Delete(_dir.Join("gamma", "mods", "Mod B"));

        var report = await _service.CheckAsync(_profile, null, TestContext.Current.CancellationToken);

        Assert.Equal(["Mod B"], report.MissingModFolders);
        Assert.True(report.NeedsFullExtract);
        Assert.Equal(1, report.ProblemCount);
    }

    [Fact]
    public async Task CheckAsync_FindsArchivesWhoseChecksumChanged()
    {
        WriteHealthyInstall();
        File.WriteAllText(_dir.Join("gamma", "downloads", "a-1.0.zip"), "damaged");
        var progress = new List<GammaHealthProgress>();

        var report = await _service.CheckAsync(_profile, progress.Add, TestContext.Current.CancellationToken);

        var damaged = Assert.Single(report.DamagedArchives);
        Assert.Equal("a-1.0.zip", damaged.Name);
        Assert.Equal(Md5("damaged"), damaged.ActualMd5);
        Assert.False(report.NeedsFullExtract);
        Assert.Equal(1, progress[^1].ArchivesDone);
    }

    [Fact]
    public async Task CheckAsync_FindsTheWrongGamePath_AndFixGamePathAsyncPointsItAtAnomaly()
    {
        WriteHealthyInstall();
        File.WriteAllText(
            _dir.Join("gamma", "ModOrganizer.ini"),
            "[General]\ngameName=STALKER Anomaly\ngamePath=@ByteArray(Z:\\\\old\\\\anomaly)\nversion=2.4.4\n"
        );

        var before = await _service.CheckAsync(_profile, null, TestContext.Current.CancellationToken);
        await _service.FixGamePathAsync(_profile, TestContext.Current.CancellationToken);
        var after = await _service.CheckAsync(_profile, null, TestContext.Current.CancellationToken);

        Assert.True(before.GamePathWrong);
        Assert.False(after.GamePathWrong);
        Assert.True(after.Healthy);
        Assert.Contains("version=2.4.4", File.ReadAllText(_dir.Join("gamma", "ModOrganizer.ini")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckAsync_FindsMissingPrograms()
    {
        WriteHealthyInstall();
        File.Delete(_dir.Join("gamma", "ModOrganizer.exe"));
        File.Delete(_dir.Join("anomaly", "bin", GammaHealthService.AnomalyExe));

        var report = await _service.CheckAsync(_profile, null, TestContext.Current.CancellationToken);

        Assert.False(report.Mo2ExeFound);
        Assert.False(report.AnomalyExeFound);
        Assert.Equal(2, report.ProblemCount);
        Assert.True(report.NeedsFullExtract);
    }

    [Fact]
    public async Task CheckAsync_WithoutListsOrIni_WarnsInsteadOfFailing()
    {
        Directory.CreateDirectory(_dir.Join("gamma"));

        var report = await _service.CheckAsync(_profile, null, TestContext.Current.CancellationToken);

        Assert.Equal(3, report.Warnings.Count);
        Assert.False(report.GamePathWrong);
        var rows = VerifyToolsViewModel.BuildHealthRows(report);
        Assert.Equal(
            [StatusState.Warning, StatusState.Warning, StatusState.Warning, StatusState.Failed],
            rows.Select(r => r.State)
        );
    }

    [Fact]
    public void DeleteArchives_RemovesThemAndIgnoresOnesAlreadyGone()
    {
        var path = _dir.WriteFile("gamma/downloads/a.zip", "x");

        _service.DeleteArchives([new DamagedArchive(path, "a.zip", "", ""), new DamagedArchive(_dir.Join("gone.zip"), "gone.zip", "", "")]);

        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(@"Z:\\home\\me\\anomaly", @"Z:\\home\\me\\anomaly", true)]
    [InlineData(@"Z:\\home\\me\\anomaly\\", @"Z:\\home\\me\\anomaly", true)]
    [InlineData(@"Z:\home\me\anomaly", @"Z:\\home\\me\\anomaly", true)]
    [InlineData(@"z:\\home\\me\\anomaly", @"Z:\\home\\me\\anomaly", true)]
    [InlineData(@"Z:\\home\\me\\Anomaly", @"Z:\\home\\me\\anomaly", false)]
    [InlineData(@"Z:\\home\\me\\anomaly2", @"Z:\\home\\me\\anomaly", false)]
    [InlineData(null, @"Z:\\home\\me\\anomaly", false)]
    public void SameGamePath(string? stored, string expected, bool same)
    {
        Assert.Equal(same, GammaHealthService.SameGamePath(stored, expected));
    }

    [Theory]
    [InlineData(@"Z:\\home\\me\\anomaly", "/home/me/anomaly")]
    [InlineData(@"C:\\Games\\Anomaly", @"C:\Games\Anomaly")]
    public void ToDisplayPath(string stored, string display)
    {
        Assert.Equal(display, GammaHealthService.ToDisplayPath(stored));
    }
}
