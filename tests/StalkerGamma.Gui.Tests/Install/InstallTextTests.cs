using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Install;

namespace StalkerGamma.Gui.Tests.Install;

public sealed class InstallTextTests
{
    private const long GB = 1024L * 1024 * 1024;

    [Theory]
    [InlineData("/home/me/Games/GAMMA", "/home/me", "~/Games/GAMMA")]
    [InlineData("/home/me", "/home/me/", "~")]
    [InlineData("/home/meadow/GAMMA", "/home/me", "/home/meadow/GAMMA")]
    [InlineData("/mnt/games/GAMMA", "/home/me", "/mnt/games/GAMMA")]
    [InlineData("/mnt/games/GAMMA", "/", "/mnt/games/GAMMA")]
    public void HomeRelative_ShortensPathsInHome(string path, string home, string expected)
    {
        Assert.Equal(expected, InstallText.HomeRelative(path, home));
    }

    [Theory]
    [InlineData(3 * GB - 1, "3 GB")]
    [InlineData(100, "1 GB")]
    [InlineData(103 * GB, "105 GB")]
    [InlineData(138 * GB, "140 GB")]
    [InlineData(140 * GB, "140 GB")]
    public void RoundedGigabytes_RoundsUp(long bytes, string expected)
    {
        Assert.Equal(expected, InstallText.RoundedGigabytes(bytes));
    }

    [Fact]
    public void AdvancedSummary_CountsChangedOptions()
    {
        Assert.Equal(
            "~/Games/GAMMA · online · default options",
            InstallText.AdvancedSummary("~/Games/GAMMA", InstallSource.Online, InstallText.Defaults)
        );
        Assert.Equal(
            "offline archive · 1 option changed",
            InstallText.AdvancedSummary(null, InstallSource.OfflineArchive, InstallText.Defaults with { Minimal = true })
        );
        Assert.Equal(
            "existing cache · 3 options changed",
            InstallText.AdvancedSummary(
                "",
                InstallSource.ExistingCache,
                InstallText.Defaults with { PreserveMcm = false, UseGitRepoMirror = true, DownloadThreads = 4 }
            )
        );
    }

    [Fact]
    public void ChangedOptionCount_IgnoresAutoRetryAndSourcePaths()
    {
        var o = InstallText.Defaults with { AutoRetry = false, Offline = true, ModListPath = "/x/modlist.txt" };

        Assert.Equal(0, InstallText.ChangedOptionCount(o));
    }

    [Fact]
    public void ResumeDescription_ListsTheSavedChoices()
    {
        var run = new ResumeRunOptions
        {
            OneClick = true,
            Command = ResumeService.FullInstallCommand,
            Install = InstallText.Defaults with { Minimal = true, Offline = true, SkipGithubDownloads = true },
            StartedUtc = new DateTimeOffset(2026, 12, 18, 14, 5, 0, TimeSpan.Zero),
        };

        Assert.Equal(
            "One-click install · minimal · offline · 1 other option · started 18 Dec at 14:05",
            InstallText.ResumeDescription(run, TimeZoneInfo.Utc)
        );
    }

    [Fact]
    public void ResumeDescription_WithoutSavedOptions()
    {
        Assert.Equal("Full install", InstallText.ResumeDescription(null, TimeZoneInfo.Utc));
        Assert.Equal(
            "Full install · 2 other options",
            InstallText.ResumeDescription(
                new ResumeRunOptions { Install = InstallText.Defaults with { UseAnomalyMirror = true, SkipExtractOnHashMatch = true } },
                TimeZoneInfo.Utc
            )
        );
    }
}
