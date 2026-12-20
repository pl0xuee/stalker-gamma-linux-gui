using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Tests.Home;

public class HomeViewModelTests
{
    private static readonly InstallState Installed = new(true, true, true, "abc1234", null, false);

    [Fact]
    public void NoProfile_IsNotInstalled() =>
        Assert.Equal(HomeStatus.NotInstalled, HomeViewModel.Classify(InstallState.NoProfile, null));

    [Fact]
    public void ProfileWithoutModOrganizer_IsNotInstalled() =>
        Assert.Equal(
            HomeStatus.NotInstalled,
            HomeViewModel.Classify(Installed with { GammaInstalled = false }, null)
        );

    [Fact]
    public void ModOrganizerPresent_IsInstalled() =>
        Assert.Equal(HomeStatus.Installed, HomeViewModel.Classify(Installed, null));

    [Theory]
    [InlineData(ResumeService.FullInstallCommand, HomeStatus.InstallUnfinished)]
    [InlineData(ResumeService.UpdateApplyCommand, HomeStatus.UpdateUnfinished)]
    public void AnUnfinishedRun_ComesBeforeTheInstalledState(string command, HomeStatus expected) =>
        Assert.Equal(expected, HomeViewModel.Classify(Installed with { HasResume = true }, command));

    [Fact]
    public void InstalledText_NamesTheVersionAndDate() =>
        Assert.Equal(
            "Version abc1234, committed 3 Mar 2026. Add it to Steam to play it with Proton.",
            HomeViewModel.DescribeInstalled(
                Installed with { GammaCommitDate = new DateTimeOffset(2026, 3, 3, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 3, 3, 12, 0, 0))) }
            )
        );

    [Fact]
    public void InstalledText_WithoutAVersion_StillSaysWhatToDo() =>
        Assert.Equal(
            "Add it to Steam to play it with Proton.",
            HomeViewModel.DescribeInstalled(Installed with { GammaCommitShort = null })
        );
}
