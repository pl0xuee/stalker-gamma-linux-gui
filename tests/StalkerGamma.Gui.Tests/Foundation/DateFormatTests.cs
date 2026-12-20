using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class DateFormatTests
{
    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute) =>
        new(new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Local));

    [Fact]
    public void Dates_AreDayMonthYear() =>
        Assert.Equal("8 Dec 2026", DateFormat.Date(Local(2026, 12, 8, 9, 5)));

    [Fact]
    public void Times_UseTheTwentyFourHourClock() =>
        Assert.Equal("8 Dec 2026, 21:05", DateFormat.DateAndTime(Local(2026, 12, 8, 21, 5)));

    [Fact]
    public void When_NamesTodayAndYesterday()
    {
        var now = Local(2026, 12, 19, 22, 0);
        Assert.Equal("Today at 09:05", DateFormat.When(Local(2026, 12, 19, 9, 5), now));
        Assert.Equal("Yesterday at 23:59", DateFormat.When(Local(2026, 12, 18, 23, 59), now));
        Assert.Equal("1 Mar at 00:00", DateFormat.When(Local(2026, 3, 1, 0, 0), now));
        Assert.Equal("31 Dec 2025 at 12:00", DateFormat.When(Local(2025, 12, 31, 12, 0), now));
    }
}
