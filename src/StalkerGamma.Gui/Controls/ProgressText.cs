using System.Globalization;

namespace StalkerGamma.Gui.Controls;

/// <summary>
/// Formats the numbers a progress readout shows, in the app's voice: "38.6 GB", "12.1 MB/s",
/// "about 41 min", and the joined stats line
/// "152 / 412 mods · 14.2 GB of 38.6 GB · 12.1 MB/s · about 41 min left".
/// </summary>
public static class ProgressText
{
    private const string Separator = " · ";
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    /// <summary>Binary units with one decimal from KB up ("512 B", "1.5 KB", "38.6 GB").</summary>
    public static string Bytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{Math.Max(bytes, 0)} B";
        }
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        // 1023.96 MB would round to "1024.0 MB"; show it as the next unit instead.
        if (Math.Round(value, 1) >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return string.Create(CultureInfo.InvariantCulture, $"{value:0.0} {Units[unit]}");
    }

    public static string Rate(double bytesPerSecond) =>
        $"{Bytes((long)Math.Max(bytesPerSecond, 0))}/s";

    /// <summary>"less than a minute", "about 41 min", "about 2 h 5 min".</summary>
    public static string Duration(TimeSpan duration)
    {
        if (duration < TimeSpan.FromMinutes(1))
        {
            return "less than a minute";
        }
        var minutes = (int)Math.Ceiling(duration.TotalMinutes);
        if (minutes < 60)
        {
            return $"about {minutes} min";
        }
        var hours = minutes / 60;
        var rest = minutes % 60;
        return rest == 0 ? $"about {hours} h" : $"about {hours} h {rest} min";
    }

    /// <summary>Whole percent, rounded down so the readout never claims 100% early.</summary>
    public static string Percent(double fraction)
    {
        var clamped = double.IsNaN(fraction) ? 0 : Math.Clamp(fraction, 0, 1);
        return $"{(int)Math.Floor(clamped * 100)}%";
    }

    /// <summary>
    /// Joins whichever parts are known: item count (when total is above zero), bytes (done of
    /// total, or just done when the total is unknown), speed (when above zero) and time left.
    /// </summary>
    public static string Stats(
        int completed,
        int total,
        string itemsLabel,
        long bytesDone,
        long bytesTotal,
        double bytesPerSecond,
        TimeSpan? remaining
    )
    {
        List<string> parts = [];
        if (total > 0)
        {
            parts.Add(
                string.IsNullOrWhiteSpace(itemsLabel)
                    ? $"{completed} / {total}"
                    : $"{completed} / {total} {itemsLabel}"
            );
        }
        // The total only counts downloads whose size is known yet, so it can trail the bytes done;
        // "142 MB of 142 MB" mid-run would read as finished.
        if (bytesTotal > bytesDone)
        {
            parts.Add($"{Bytes(bytesDone)} of {Bytes(bytesTotal)}");
        }
        else if (bytesDone > 0)
        {
            parts.Add(Bytes(bytesDone));
        }
        if (bytesPerSecond > 0)
        {
            parts.Add(Rate(bytesPerSecond));
        }
        if (remaining is { } left && left >= TimeSpan.Zero)
        {
            parts.Add($"{Duration(left)} left");
        }
        return string.Join(Separator, parts);
    }
}
