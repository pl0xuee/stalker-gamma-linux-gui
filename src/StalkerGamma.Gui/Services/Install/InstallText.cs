using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace StalkerGamma.Gui.Services.Install;

/// <summary>Where the files for an install come from.</summary>
public enum InstallSource
{
    /// <summary>Download everything (archives already in the cache are reused).</summary>
    Online,

    /// <summary>Unpack a .tar made for offline installs, then install from it.</summary>
    OfflineArchive,

    /// <summary>Install from a download cache that's already filled, with two list files.</summary>
    ExistingCache,
}

/// <summary>The Install page's short texts that are worth testing on their own.</summary>
public static class InstallText
{
    private const long GB = 1024L * 1024 * 1024;

    /// <summary>The choices the Advanced section starts with.</summary>
    public static readonly InstallRunOptions Defaults = new(
        Minimal: false,
        SkipGithubDownloads: false,
        SkipExtractOnHashMatch: false,
        PreserveUserLtx: true,
        PreserveMcm: true,
        UseAnomalyMirror: false,
        UseGitRepoMirror: false,
        AutoRetry: true,
        ModPackMakerPath: null,
        ModListPath: null,
        Offline: false,
        DownloadThreads: null
    );

    /// <summary>"/home/me/Games/GAMMA" as "~/Games/GAMMA".</summary>
    public static string HomeRelative(string path) =>
        HomeRelative(path, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    internal static string HomeRelative(string path, string home)
    {
        if (string.IsNullOrEmpty(home) || home == "/")
        {
            return path;
        }
        home = Path.TrimEndingDirectorySeparator(home);
        if (path == home)
        {
            return "~";
        }
        return path.StartsWith(home + "/", StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }

    /// <summary>
    /// A size as a round figure for estimates: whole gigabytes below 10 GB, else up to the next
    /// 5 GB ("140 GB", "105 GB", "3 GB").
    /// </summary>
    public static string RoundedGigabytes(long bytes)
    {
        var gb = (double)bytes / GB;
        var rounded = gb < 10 ? Math.Ceiling(gb) : Math.Ceiling(gb / 5) * 5;
        return string.Create(CultureInfo.InvariantCulture, $"{Math.Max(rounded, 1):0} GB");
    }

    /// <summary>How many of the Advanced choices differ from <see cref="Defaults"/>.</summary>
    public static int ChangedOptionCount(InstallRunOptions o) =>
        new[]
        {
            o.Minimal != Defaults.Minimal,
            o.SkipGithubDownloads != Defaults.SkipGithubDownloads,
            o.SkipExtractOnHashMatch != Defaults.SkipExtractOnHashMatch,
            o.PreserveUserLtx != Defaults.PreserveUserLtx,
            o.PreserveMcm != Defaults.PreserveMcm,
            o.UseAnomalyMirror != Defaults.UseAnomalyMirror,
            o.UseGitRepoMirror != Defaults.UseGitRepoMirror,
            o.DownloadThreads is not null,
        }.Count(changed => changed);

    /// <summary>The Advanced header's one-line summary: "~/Games/GAMMA · offline archive · 2 options changed".</summary>
    public static string AdvancedSummary(string? location, InstallSource source, InstallRunOptions o)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(location))
        {
            parts.Add(HomeRelative(location));
        }
        parts.Add(
            source switch
            {
                InstallSource.OfflineArchive => "offline archive",
                InstallSource.ExistingCache => "existing cache",
                _ => "online",
            }
        );
        var changed = ChangedOptionCount(o);
        parts.Add(
            changed switch
            {
                0 => "default options",
                1 => "1 option changed",
                _ => $"{changed} options changed",
            }
        );
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// What an interrupted run was, for the Resume hero: "One-click install · minimal · offline ·
    /// started Dec 18, 2:05 PM". Null options (a resume.txt left by the CLI) give just the command.
    /// </summary>
    public static string ResumeDescription(ResumeRunOptions? run, TimeZoneInfo zone)
    {
        var parts = new List<string> { run?.OneClick == true ? "One-click install" : "Full install" };
        if (run?.Install is { } o)
        {
            if (o.Minimal)
            {
                parts.Add("minimal");
            }
            if (o.Offline)
            {
                parts.Add("offline");
            }
            if (ChangedOptionCount(o with { Minimal = Defaults.Minimal }) is var others and > 0)
            {
                parts.Add(others == 1 ? "1 other option" : $"{others} other options");
            }
        }
        if (run is { StartedUtc: var started } && started != default)
        {
            var local = TimeZoneInfo.ConvertTime(started, zone).DateTime;
            parts.Add($"started {DateFormat.DayAndMonth(local)} at {DateFormat.Time(local)}");
        }
        return string.Join(" · ", parts);
    }
}
