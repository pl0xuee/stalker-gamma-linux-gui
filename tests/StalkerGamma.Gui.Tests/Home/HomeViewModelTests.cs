using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Play;
using StalkerGamma.Gui.Services.Steam;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Tests.Home;

public class HomeViewModelTests
{
    private static readonly InstallState Installed = new(true, true, true, "abc1234", null, false);

    private static readonly SteamInstallation SteamRoot = new("/home/u/.steam/steam", "39734273");

    private static readonly ShortcutEntry Shortcut = new(
        3456789012,
        "S.T.A.L.K.E.R. G.A.M.M.A.",
        "/usr/bin/env",
        "/home/u/Games/GAMMA",
        ""
    );

    private static readonly SteamStatus InSteam = new(
        SteamRoot,
        Shortcut,
        "GE-Proton9-20",
        "/home/u/.steam/steam/steamapps/compatdata/3456789012/pfx"
    );

    private static readonly SteamStatus SteamWithoutShortcut = new(SteamRoot, null, null, null);

    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute) =>
        new(new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Local));

    private static HeroState Hero(
        InstallState state,
        SteamStatus steam,
        string? pending = null,
        RunningApp running = RunningApp.None,
        string? busy = null,
        bool launching = false
    ) => HomeViewModel.ChooseHero(state, pending, steam, running, busy, launching);

    // Hero

    [Fact]
    public void NoProfile_OffersTheInstall()
    {
        var hero = Hero(InstallState.NoProfile, SteamStatus.NotFound);
        Assert.Equal(HeroKind.Install, hero.Kind);
        Assert.Equal("Install GAMMA", hero.Button);
        Assert.True(hero.CanAct);
    }

    [Fact]
    public void ProfileWithoutModOrganizer_OffersTheInstall() =>
        Assert.Equal(HeroKind.Install, Hero(Installed with { GammaInstalled = false }, InSteam).Kind);

    [Theory]
    [InlineData(ResumeService.FullInstallCommand, HeroKind.ResumeInstall, "Resume install")]
    [InlineData(ResumeService.UpdateApplyCommand, HeroKind.ResumeUpdate, "Resume update")]
    public void AnUnfinishedRun_ComesBeforeEverythingElse(string command, HeroKind kind, string button)
    {
        var hero = Hero(Installed with { HasResume = true }, InSteam, command);
        Assert.Equal(kind, hero.Kind);
        Assert.Equal(button, hero.Button);
    }

    [Fact]
    public void AnUnfinishedFirstInstall_IsResumedEvenBeforeModOrganizerExists() =>
        Assert.Equal(
            HeroKind.ResumeInstall,
            Hero(
                Installed with { GammaInstalled = false, HasResume = true },
                SteamStatus.NotFound,
                ResumeService.FullInstallCommand
            ).Kind
        );

    [Fact]
    public void InstalledButNotInSteam_OffersToAddIt()
    {
        var hero = Hero(Installed, SteamWithoutShortcut);
        Assert.Equal(HeroKind.AddToSteam, hero.Kind);
        Assert.Equal("Add to Steam", hero.Button);
        Assert.DoesNotContain("wasn't found", hero.Text);
    }

    [Fact]
    public void WithoutSteam_TheAddToSteamTextSaysSteamIsMissing() =>
        Assert.Contains("Steam wasn't found", Hero(Installed, SteamStatus.NotFound).Text);

    [Fact]
    public void InSteam_OffersPlayAndNamesTheShortcutAndProton()
    {
        var hero = Hero(Installed, InSteam);
        Assert.Equal(HeroKind.Play, hero.Kind);
        Assert.Equal("Play", hero.Button);
        Assert.True(hero.CanAct);
        Assert.False(hero.IsActive);
        Assert.Equal("Launches \"S.T.A.L.K.E.R. G.A.M.M.A.\" through Steam with GE-Proton9-20", hero.Caption);
    }

    [Fact]
    public void InSteamWithoutProton_StillPlaysButSaysSo()
    {
        var hero = Hero(Installed, InSteam with { ProtonName = null });
        Assert.True(hero.CanAct);
        Assert.Contains("No Proton version is set", hero.Caption);
    }

    [Theory]
    [InlineData(RunningApp.Game, "GAMMA is running")]
    [InlineData(RunningApp.ModOrganizer, "Mod Organizer is open")]
    public void WhileRunning_PlayIsDisabledAndSpins(RunningApp running, string title)
    {
        var hero = Hero(Installed, InSteam, running: running);
        Assert.Equal(HeroKind.Play, hero.Kind);
        Assert.Equal("Running", hero.Button);
        Assert.Equal(title, hero.Title);
        Assert.False(hero.CanAct);
        Assert.True(hero.IsActive);
    }

    [Fact]
    public void WhileLaunching_PlayIsDisabledAndSpins()
    {
        var hero = Hero(Installed, InSteam, launching: true);
        Assert.Equal("Starting", hero.Button);
        Assert.False(hero.CanAct);
        Assert.True(hero.IsActive);
    }

    [Fact]
    public void RunningWins_OverLaunching() =>
        Assert.Equal("Running", Hero(Installed, InSteam, running: RunningApp.Game, launching: true).Button);

    [Fact]
    public void WhileBusy_PlayIsDisabledAndNamesTheOperation()
    {
        var hero = Hero(Installed, InSteam, busy: "Update");
        Assert.Equal("Play", hero.Button);
        Assert.False(hero.CanAct);
        Assert.Equal("Busy: Update", hero.Caption);
    }

    [Fact]
    public void WhileBusy_ButtonsThatOnlyOpenAPage_StayEnabled()
    {
        var hero = Hero(Installed, SteamWithoutShortcut, busy: "Verify");
        Assert.True(hero.CanAct);
        Assert.Equal("Busy: Verify", hero.Caption);
    }

    // Installed version

    [Fact]
    public void Version_ShowsTheShortShaAndCommitDate()
    {
        var card = HomeViewModel.DescribeVersion(Installed with { GammaCommitDate = Local(2026, 3, 3, 12, 0) });
        Assert.Equal("abc1234", card.Value);
        Assert.Equal("Committed 3 Mar 2026", card.Detail);
        Assert.True(card.IsCommit);
    }

    [Fact]
    public void Version_WithoutADate_SaysSo() =>
        Assert.Equal("Commit date unknown", HomeViewModel.DescribeVersion(Installed).Detail);

    [Fact]
    public void Version_WithoutACommit_IsNotShownAsOne()
    {
        var card = HomeViewModel.DescribeVersion(Installed with { GammaCommitShort = null });
        Assert.Equal("Installed", card.Value);
        Assert.False(card.IsCommit);
    }

    // Updates

    private static readonly DateTimeOffset Now = new(2026, 12, 19, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Updates_NeverChecked_OffersACheck()
    {
        var card = HomeViewModel.DescribeUpdates(UpdateCheckOutcome.Never, 0, null, false, null, Now);
        Assert.Equal(UpdatesCardKind.Never, card.Kind);
        Assert.Equal("Never checked", card.Title);
        Assert.Equal("Check now", card.Action);
    }

    [Fact]
    public void Updates_UpToDate_SaysWhenItWasChecked()
    {
        var card = HomeViewModel.DescribeUpdates(UpdateCheckOutcome.UpToDate, 0, Now.AddHours(-2), false, null, Now);
        Assert.Equal(UpdatesCardKind.UpToDate, card.Kind);
        Assert.Equal("Up to date", card.Title);
        Assert.Equal("Checked 2 h ago", card.Detail);
        Assert.Null(card.Action);
    }

    [Theory]
    [InlineData(1, "1 update waiting")]
    [InlineData(3, "3 updates waiting")]
    public void Updates_Waiting_CountsThemAndOffersAView(int pending, string title)
    {
        var card = HomeViewModel.DescribeUpdates(
            UpdateCheckOutcome.UpdatesAvailable,
            pending,
            Now.AddMinutes(-5),
            false,
            null,
            Now
        );
        Assert.Equal(UpdatesCardKind.Waiting, card.Kind);
        Assert.Equal(title, card.Title);
        Assert.Equal("Checked 5 min ago", card.Detail);
        Assert.Equal("View", card.Action);
    }

    [Fact]
    public void Updates_AvailableButNoneLeft_IsUpToDate() =>
        Assert.Equal(
            UpdatesCardKind.UpToDate,
            HomeViewModel.DescribeUpdates(UpdateCheckOutcome.UpdatesAvailable, 0, Now, false, null, Now).Kind
        );

    [Fact]
    public void Updates_Failed_ShowsTheErrorAndOffersARetry()
    {
        var card = HomeViewModel.DescribeUpdates(UpdateCheckOutcome.Failed, 0, null, false, "No connection.", Now);
        Assert.Equal(UpdatesCardKind.Failed, card.Kind);
        Assert.Equal("Check failed", card.Title);
        Assert.Equal("No connection.", card.Detail);
        Assert.Equal("Try again", card.Action);
    }

    [Fact]
    public void Updates_WhileChecking_HasNoAction()
    {
        var card = HomeViewModel.DescribeUpdates(UpdateCheckOutcome.Failed, 0, null, true, "x", Now);
        Assert.Equal(UpdatesCardKind.Checking, card.Kind);
        Assert.Null(card.Action);
    }

    // Steam

    [Fact]
    public void Steam_NotFound_NeedsSetup()
    {
        var card = HomeViewModel.DescribeSteam(Installed, SteamStatus.NotFound);
        Assert.Equal(SteamCardKind.NotFound, card.Kind);
        Assert.True(card.NeedsSetup);
    }

    [Fact]
    public void Steam_Unreadable_ShowsTheProblem()
    {
        var card = HomeViewModel.DescribeSteam(Installed, SteamWithoutShortcut with { Problem = "Broken." });
        Assert.Equal(SteamCardKind.Unreadable, card.Kind);
        Assert.Equal("Broken.", card.Detail);
    }

    [Fact]
    public void Steam_NotAdded_IsNotSetUp()
    {
        var card = HomeViewModel.DescribeSteam(Installed, SteamWithoutShortcut);
        Assert.Equal(SteamCardKind.NotAdded, card.Kind);
        Assert.Equal("Not set up", card.Title);
        Assert.True(card.NeedsSetup);
    }

    [Fact]
    public void Steam_Added_ShowsTheShortcutProtonAndPrefix()
    {
        var card = HomeViewModel.DescribeSteam(Installed, InSteam);
        Assert.Equal(SteamCardKind.Added, card.Kind);
        Assert.Equal("S.T.A.L.K.E.R. G.A.M.M.A.", card.Title);
        Assert.Equal("GE-Proton9-20", card.Proton);
        Assert.True(card.PrefixReady);
        Assert.Null(card.Detail);
        Assert.False(card.NeedsSetup);
    }

    [Fact]
    public void Steam_AddedWithoutProton_NeedsSetup()
    {
        var card = HomeViewModel.DescribeSteam(Installed, InSteam with { ProtonName = null });
        Assert.Null(card.Proton);
        Assert.True(card.NeedsSetup);
        Assert.Contains("no Proton version", card.Detail);
    }

    [Fact]
    public void Steam_ComponentsMissing_PointsToRepair()
    {
        var card = HomeViewModel.DescribeSteam(Installed, InSteam with { MissingComponents = ["vcrun2022", "d3dx9"] });
        Assert.True(card.PrefixReady);
        Assert.True(card.ComponentsMissing);
        Assert.False(card.ComponentsReady);
        Assert.True(card.NeedsSetup);
        Assert.Equal("Repair", card.Action);
        Assert.Equal("2 Windows components GAMMA needs are missing. Repair them on the Steam page.", card.Detail);
    }

    [Fact]
    public void Steam_AllComponentsInstalled_IsReady()
    {
        var card = HomeViewModel.DescribeSteam(Installed, InSteam with { MissingComponents = [] });
        Assert.True(card.ComponentsReady);
        Assert.False(card.NeedsSetup);
        Assert.Null(card.Detail);
    }

    [Fact]
    public void InstallPitch_UsesTheInstallPagesEstimates()
    {
        Assert.Contains("about 45 GB", HomeViewModel.InstallPitch);
        Assert.Contains("about 140 GB of disk space", HomeViewModel.InstallPitch);
    }

    [Fact]
    public void Steam_AddedWithoutPrefix_NeedsSetup()
    {
        var card = HomeViewModel.DescribeSteam(Installed, InSteam with { PrefixPath = null });
        Assert.False(card.PrefixReady);
        Assert.True(card.NeedsSetup);
        Assert.Contains("prefix", card.Detail);
    }

    // Crash card

    private static CrashReport Report(bool fatal, DateTimeOffset at) => new("/l/xray_steamuser.log", at, fatal, "FATAL ERROR");

    [Fact]
    public void Crash_IsShownForTwoWeeks()
    {
        Assert.True(HomeViewModel.ShouldShowCrash(Report(true, Now.AddDays(-13)), Now));
        Assert.False(HomeViewModel.ShouldShowCrash(Report(true, Now.AddDays(-15)), Now));
    }

    [Fact]
    public void Crash_IsHiddenWithoutAFatalError()
    {
        Assert.False(HomeViewModel.ShouldShowCrash(Report(false, Now), Now));
        Assert.False(HomeViewModel.ShouldShowCrash(null, Now));
    }

    [Fact]
    public void CrashPreview_SkipsBlankLinesAndStopsAtSix()
    {
        var (text, hasMore) = HomeViewModel.PreviewOf("FATAL ERROR\n\na\nb\nc\nd\ne\nf");
        Assert.Equal("FATAL ERROR\na\nb\nc\nd\ne", text);
        Assert.True(hasMore);
    }

    [Fact]
    public void CrashPreview_OfAShortExcerpt_HasNoMore()
    {
        var (text, hasMore) = HomeViewModel.PreviewOf("FATAL ERROR\n\na");
        Assert.Equal("FATAL ERROR\na", text);
        Assert.False(hasMore);
    }

    // Wording

    [Theory]
    [InlineData(0.5, "just now")]
    [InlineData(5, "5 min ago")]
    [InlineData(125, "2 h ago")]
    [InlineData(60 * 30, "yesterday")]
    [InlineData(60 * 24 * 3 + 1, "3 days ago")]
    public void Ago_RoundsDown(double minutes, string expected) =>
        Assert.Equal(expected, HomeViewModel.Ago(Now.AddMinutes(-minutes), Now));

    [Fact]
    public void When_NamesTodayYesterdayOrTheDate()
    {
        var now = Local(2026, 12, 19, 22, 0);
        Assert.Equal("Today at 21:04", HomeViewModel.When(Local(2026, 12, 19, 21, 4), now));
        Assert.Equal("Yesterday at 09:30", HomeViewModel.When(Local(2026, 12, 18, 9, 30), now));
        Assert.Equal("3 Dec at 18:00", HomeViewModel.When(Local(2026, 12, 3, 18, 0), now));
        Assert.Equal("30 Dec 2025 at 18:00", HomeViewModel.When(Local(2025, 12, 30, 18, 0), now));
    }

    [Theory]
    [InlineData("/home/u/Games/GAMMA", "/home/u", "~/Games/GAMMA")]
    [InlineData("/home/u", "/home/u", "~")]
    [InlineData("/home/user2/x", "/home/u", "/home/user2/x")]
    [InlineData("/mnt/games", "/", "/mnt/games")]
    public void Tilde_ShortensOnlyTheHomeFolder(string path, string home, string expected) =>
        Assert.Equal(expected, HomeViewModel.Tilde(path, home));
}
