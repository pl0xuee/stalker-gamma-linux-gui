using System;
using System.Globalization;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// The one way the app writes dates and times, on every page: "18 Dec 2026", "18 Dec" and a
/// 24-hour "21:04", the same clock as the activity log. Times are shown in the local time zone.
/// </summary>
public static class DateFormat
{
    /// <summary>"18 Dec 2026".</summary>
    public static string Date(DateTimeOffset at) => Date(at.ToLocalTime().DateTime);

    /// <summary>"18 Dec 2026", for a time that is already local.</summary>
    public static string Date(DateTime local) => local.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>"18 Dec", for a time that is already local.</summary>
    public static string DayAndMonth(DateTime local) => local.ToString("d MMM", CultureInfo.InvariantCulture);

    /// <summary>"18 Dec 2026, 21:04".</summary>
    public static string DateAndTime(DateTimeOffset at) => DateAndTime(at.ToLocalTime().DateTime);

    /// <summary>"18 Dec 2026, 21:04", for a time that is already local.</summary>
    public static string DateAndTime(DateTime local) => $"{Date(local)}, {Time(local)}";

    /// <summary>"21:04", for a time that is already local.</summary>
    public static string Time(DateTime local) => local.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"Today at 21:04", "Yesterday at 21:04", "3 Mar at 21:04", or with the year when it isn't this year.</summary>
    public static string When(DateTimeOffset at, DateTimeOffset now)
    {
        var local = at.ToLocalTime().DateTime;
        var today = now.ToLocalTime().Date;
        var day = local.Date == today ? "Today"
            : local.Date == today.AddDays(-1) ? "Yesterday"
            : local.Year == today.Year ? DayAndMonth(local)
            : Date(local);
        return $"{day} at {Time(local)}";
    }
}
