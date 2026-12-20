using StalkerGamma.Gui.Services.Updates;

namespace StalkerGamma.Gui.Tests.Updates;

public sealed class RelativeTimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(59, "just now")]
    [InlineData(60, "1 min ago")]
    [InlineData(59 * 60, "59 min ago")]
    [InlineData(60 * 60, "1 h ago")]
    [InlineData(23 * 3600 + 3599, "23 h ago")]
    [InlineData(24 * 3600, "yesterday")]
    [InlineData(2 * 86400, "2 days ago")]
    [InlineData(6 * 86400, "6 days ago")]
    public void Recent(int secondsAgo, string expected) =>
        Assert.Equal(expected, RelativeTime.Ago(Now.AddSeconds(-secondsAgo), Now));

    [Fact]
    public void AWeekOrMore_ShowsTheDate()
    {
        Assert.Equal("on May 1", RelativeTime.Ago(new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero), Now));
        Assert.Equal(
            "on Dec 3, 2025",
            RelativeTime.Ago(new DateTimeOffset(2025, 12, 3, 12, 0, 0, TimeSpan.Zero), Now)
        );
    }

    [Fact]
    public void AFutureTime_ReadsAsJustNow() => Assert.Equal("just now", RelativeTime.Ago(Now.AddMinutes(5), Now));
}
