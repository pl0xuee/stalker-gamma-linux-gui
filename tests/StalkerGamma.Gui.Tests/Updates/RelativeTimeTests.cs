using StalkerGamma.Gui.Services.Updates;

namespace StalkerGamma.Gui.Tests.Updates;

public sealed class RelativeTimeTests
{
    // Local times: the date shown is the local one, so UTC inputs would change day east of UTC+11.
    private static readonly DateTimeOffset Now = Local(2026, 6, 15);

    private static DateTimeOffset Local(int year, int month, int day) =>
        new(new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Local));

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
        Assert.Equal("on 1 May", RelativeTime.Ago(Local(2026, 5, 1), Now));
        Assert.Equal("on 3 Dec 2025", RelativeTime.Ago(Local(2025, 12, 3), Now));
    }

    [Fact]
    public void AFutureTime_ReadsAsJustNow() => Assert.Equal("just now", RelativeTime.Ago(Now.AddMinutes(5), Now));
}
