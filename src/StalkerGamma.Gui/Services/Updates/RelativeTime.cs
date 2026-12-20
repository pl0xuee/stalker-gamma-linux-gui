using System;
using System.Globalization;

namespace StalkerGamma.Gui.Services.Updates;

/// <summary>"just now", "2 min ago", "3 h ago", "yesterday", "4 days ago", then a date.</summary>
public static class RelativeTime
{
    public static string Ago(DateTimeOffset then, DateTimeOffset now)
    {
        var elapsed = now - then;
        if (elapsed < TimeSpan.FromMinutes(1))
        {
            return "just now";
        }
        if (elapsed < TimeSpan.FromHours(1))
        {
            return $"{(int)elapsed.TotalMinutes} min ago";
        }
        if (elapsed < TimeSpan.FromHours(24))
        {
            return $"{(int)elapsed.TotalHours} h ago";
        }
        var days = (int)elapsed.TotalDays;
        if (days == 1)
        {
            return "yesterday";
        }
        if (days < 7)
        {
            return $"{days} days ago";
        }
        var local = then.ToLocalTime();
        return local.Year == now.ToLocalTime().Year
            ? $"on {local.ToString("MMM d", CultureInfo.InvariantCulture)}"
            : $"on {local.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
    }
}
