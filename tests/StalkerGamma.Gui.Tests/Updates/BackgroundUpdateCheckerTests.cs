using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Updates;

namespace StalkerGamma.Gui.Tests.Updates;

public sealed class BackgroundUpdateCheckerTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly GuiSettings On = new() { CheckUpdatesOnStartup = true };
    private static readonly GuiSettings Off = new() { CheckUpdatesOnStartup = false };

    private static bool Gamma(
        DateTimeOffset? last,
        GuiSettings? settings = null,
        bool hasProfile = true,
        bool installed = true,
        bool busy = false
    ) => BackgroundUpdateChecker.ShouldCheckGamma(last, Now, settings ?? On, hasProfile, installed, busy);

    [Fact]
    public void Gamma_NeverChecked_IsDue() => Assert.True(Gamma(null));

    [Fact]
    public void Gamma_CheckedOverSixHoursAgo_IsDue() => Assert.True(Gamma(Now.AddHours(-6).AddMinutes(-1)));

    [Fact]
    public void Gamma_CheckedExactlySixHoursAgo_IsDue() => Assert.True(Gamma(Now.AddHours(-6)));

    [Fact]
    public void Gamma_CheckedRecently_Waits() => Assert.False(Gamma(Now.AddHours(-5).AddMinutes(-59)));

    [Fact]
    public void Gamma_LastCheckInTheFuture_IsDue() => Assert.True(Gamma(Now.AddDays(1)));

    [Fact]
    public void Gamma_TurnedOff_NeverRuns() => Assert.False(Gamma(null, Off));

    [Fact]
    public void Gamma_NeedsAProfileAnInstallAndAnIdleRunner()
    {
        Assert.False(Gamma(null, hasProfile: false));
        Assert.False(Gamma(null, installed: false));
        Assert.False(Gamma(null, busy: true));
    }

    [Fact]
    public void App_ChecksAtMostDaily()
    {
        Assert.True(BackgroundUpdateChecker.ShouldCheckApp(null, Now, On));
        Assert.True(BackgroundUpdateChecker.ShouldCheckApp(Now.AddHours(-24), Now, On));
        Assert.False(BackgroundUpdateChecker.ShouldCheckApp(Now.AddHours(-23), Now, On));
        Assert.False(BackgroundUpdateChecker.ShouldCheckApp(null, Now, Off));
    }

    private static AppUpdateCheck Release(bool newer, string tag = "v1.4.0") =>
        new(newer, "1.3.0", tag, "https://github.com/example/releases/tag/" + tag, null, null);

    [Fact]
    public void AppUpdate_NewerRelease_IsReportedWithoutTheV()
    {
        var update = AppUpdateInfo.From(Release(newer: true) with { AssetUrl = "https://example.invalid/app", AssetSha256 = "abc" });

        Assert.NotNull(update);
        Assert.Equal("1.4.0", update.Version);
        Assert.Equal("https://github.com/example/releases/tag/v1.4.0", update.ReleaseUrl);
        Assert.Equal("https://example.invalid/app", update.AssetUrl);
        Assert.Equal("abc", update.AssetSha256);
    }

    [Fact]
    public void AppUpdate_SameOrOlder_IsNotReported() =>
        Assert.Null(AppUpdateInfo.From(Release(newer: false)));
}
