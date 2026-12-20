using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Maintenance;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Tests.Tools;

public class ToolsViewModelTests
{
    [Fact]
    public void ToolGuards_ExplainTheFirstReasonATool_CantRun()
    {
        Assert.Equal(Strings.NoActiveProfile, ToolGuards.Reading(hasProfile: false, busy: true, gameRunning: true));
        Assert.Equal(Strings.FinishRunningOperation, ToolGuards.Reading(true, busy: true, gameRunning: true));
        Assert.Equal(ToolGuards.CloseGame, ToolGuards.Reading(true, false, gameRunning: true));
        Assert.Null(ToolGuards.Reading(true, false, false));

        Assert.Equal(ToolGuards.CloseGameAndMo2, ToolGuards.Changing(true, false, gameRunning: false, mo2Running: true));
        Assert.Null(ToolGuards.Changing(true, false, false, false));
    }

    [Fact]
    public void ToolGuards_Failure_RewordsKindsThatTalkAboutResume()
    {
        var message = ToolGuards.Failure("Couldn't", new UserFacingError(FailureKind.DiskFull, "Disk full", "Press Resume", "detail", null, CanResume: true));

        Assert.Equal(CalloutSeverity.Danger, message.Severity);
        Assert.Equal("Disk full", message.Title);
        Assert.DoesNotContain("Resume", message.Message, StringComparison.Ordinal);
    }

    private static GammaHealthReport Report(
        IReadOnlyList<string>? missingMods = null,
        IReadOnlyList<DamagedArchive>? damaged = null,
        string? gamePath = @"Z:\\home\\me\\anomaly",
        bool mo2 = true,
        bool anomaly = true
    ) =>
        new(
            EnabledMods: 400,
            MissingModFolders: missingMods ?? [],
            ArchivesChecked: 300,
            ArchivesNotCached: 2,
            DamagedArchives: damaged ?? [],
            IniFound: true,
            GamePath: gamePath,
            ExpectedGamePath: @"Z:\\home\\me\\anomaly",
            Mo2ExeFound: mo2,
            AnomalyExeFound: anomaly,
            Warnings: []
        );

    [Fact]
    public void BuildHealthRows_Healthy_IsAllOk()
    {
        var rows = VerifyToolsViewModel.BuildHealthRows(Report());

        Assert.All(rows, r => Assert.Equal(StatusState.Ok, r.State));
        Assert.Equal("All 400 enabled mods are installed.", rows[0].Detail);
        Assert.Equal("300 archives match their ModDB checksum. 2 archives aren't in the cache and will download when needed.", rows[1].Detail);
    }

    [Fact]
    public void BuildHealthRows_ListsEachProblem_AndOffersFixOnlyForTheGameFolder()
    {
        var rows = VerifyToolsViewModel.BuildHealthRows(
            Report(
                missingMods: ["Mod B"],
                damaged: [new DamagedArchive("/c/a.zip", "a.zip", "x", "y")],
                gamePath: @"Z:\\old\\anomaly",
                mo2: false
            )
        );

        Assert.Equal([StatusState.Failed, StatusState.Failed, StatusState.Failed, StatusState.Failed], rows.Select(r => r.State));
        Assert.Equal(["Mod B"], rows[0].Items);
        Assert.Equal("1 of 400 enabled mods isn't in the mods folder.", rows[0].Detail);
        Assert.Equal(["a.zip"], rows[1].Items);
        Assert.Contains("/old/anomaly", rows[2].Detail, StringComparison.Ordinal);
        Assert.Equal([false, false, true, false], rows.Select(r => r.CanFix));
        Assert.Equal("ModOrganizer.exe in the GAMMA folder is missing.", rows[3].Detail);
    }

    [Fact]
    public void UsageChip_ColoursOnlyTheFreeSpaceTile_AtTheSharedThreshold()
    {
        var size = new UsageChip("GAMMA", "26.8 KB");
        var plenty = new UsageChip("Free", "40 GB", DiskInfoService.LowFreeSpaceBytes);
        var low = new UsageChip("Free", "7.3 GB", DiskInfoService.LowFreeSpaceBytes - 1);

        Assert.False(size.IsFreeOk);
        Assert.False(size.IsFreeLow);
        Assert.True(plenty.IsFreeOk);
        Assert.False(plenty.IsFreeLow);
        Assert.False(low.IsFreeOk);
        Assert.True(low.IsFreeLow);
    }

    [Fact]
    public void UnfinishedRun_SendsAnUpdateToUpdates_AndAnInstallToInstall()
    {
        var update = UnfinishedRun.For(new PendingResume(ResumeService.UpdateApplyCommand, "/g/.resume"));
        var install = UnfinishedRun.For(new PendingResume(ResumeService.FullInstallCommand, "/g/.resume"));

        Assert.Equal(PageKey.Updates, update.Page);
        Assert.Equal("Go to Updates", update.GoText);
        Assert.Equal(
            "An update didn't finish and may still need these archives. Resume or discard it on the Updates page first.",
            DiskToolsViewModel.PausedText(update)
        );
        Assert.Equal(PageKey.Install, install.Page);
        Assert.Equal("Go to Install", install.GoText);
        Assert.Equal(
            "An install didn't finish and may still need these archives. Resume or discard it on the Install page first.",
            DiskToolsViewModel.PausedText(install)
        );
    }
}
