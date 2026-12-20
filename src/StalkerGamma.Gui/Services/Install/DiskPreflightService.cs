using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Services.Install;

/// <summary>The three folders an install writes to.</summary>
public sealed record InstallFolders(string Anomaly, string Gamma, string Cache)
{
    /// <summary>The layout a new profile gets: anomaly, gamma and cache side by side under <paramref name="root"/>.</summary>
    public static InstallFolders Under(string root)
    {
        var full = Path.GetFullPath(root);
        return new(Path.Join(full, "anomaly"), Path.Join(full, "gamma"), Path.Join(full, "cache"));
    }

    public static InstallFolders Of(CliProfile p) => new(p.Anomaly, p.Gamma, p.Cache);
}

/// <summary>Space one folder still needs.</summary>
public sealed record FolderNeed(string Label, string Path, long Bytes);

/// <summary>What the install needs from one filesystem.</summary>
/// <param name="FreeBytes">Null when the free space can't be read.</param>
/// <param name="Labels">The folders that live on it, e.g. "Anomaly", "GAMMA".</param>
public sealed record DiskNeed(
    string MountPoint,
    string? FsType,
    long RequiredBytes,
    long? FreeBytes,
    IReadOnlyList<string> Labels
)
{
    public bool IsShort => FreeBytes is { } free && free < RequiredBytes;
}

/// <param name="Problems">Reasons the install can't start at all.</param>
/// <param name="Warnings">Things that will likely break the game once installed.</param>
public sealed record DiskPreflightResult(
    IReadOnlyList<string> Problems,
    IReadOnlyList<DiskNeed> Disks,
    IReadOnlyList<string> Warnings
)
{
    /// <summary>The disk with the biggest gap between what's needed and what's free.</summary>
    public DiskNeed? Shortfall =>
        Disks.Where(d => d.IsShort).OrderByDescending(d => d.RequiredBytes - d.FreeBytes!.Value).FirstOrDefault();
}

/// <summary>
/// Checks before an install that the folders make sense and that their disks have room, so a
/// full disk or a bad layout shows up before the download instead of an hour into it.
/// </summary>
public sealed class DiskPreflightService(DiskInfoService disk)
{
    private const long GB = 1024L * 1024 * 1024;

    // Sizes of a complete GAMMA install (December 2026 modpack): the extracted Anomaly folder,
    // the GAMMA folder with every mod extracted, and the download cache with every archive.
    // GOG lists 130 GB for the same modpack without the separate cache. Raise these as the
    // modpack grows.
    public const long AnomalyBytes = 18 * GB;
    public const long GammaBytes = 75 * GB;
    public const long CacheBytes = 45 * GB;

    /// <summary>With Minimal, archives are deleted once extracted; the cache peaks at about this.</summary>
    public const long MinimalCachePeakBytes = 10 * GB;

    /// <summary>Filesystems Proton can't run a Windows game from reliably, by their mountinfo type.</summary>
    private static readonly Dictionary<string, string> UnreliableFilesystems = new(StringComparer.Ordinal)
    {
        ["ntfs"] = "an NTFS",
        ["ntfs3"] = "an NTFS",
        ["fuseblk"] = "an NTFS",
        ["exfat"] = "an exFAT",
        ["vfat"] = "a FAT32",
    };

    public static long EstimateTotal(bool minimal) =>
        AnomalyBytes + GammaBytes + (minimal ? MinimalCachePeakBytes : CacheBytes);

    /// <summary>
    /// Space each folder still needs: the estimate less what's already there (a reinstall or a
    /// cache from an earlier run), never below zero.
    /// </summary>
    public static IReadOnlyList<FolderNeed> Estimate(
        InstallFolders folders,
        bool minimal,
        Func<string, long> existingBytes
    ) =>
        [
            Need("Anomaly", folders.Anomaly, AnomalyBytes, existingBytes),
            Need("GAMMA", folders.Gamma, GammaBytes, existingBytes),
            Need("Cache", folders.Cache, minimal ? MinimalCachePeakBytes : CacheBytes, existingBytes),
        ];

    /// <summary>Adds up the needs of folders that share a filesystem, so two folders on one disk are counted together.</summary>
    public static IReadOnlyList<DiskNeed> GroupByDisk(
        IReadOnlyList<FolderNeed> needs,
        Func<string, MountInfo?> mountOf,
        Func<string, long?> freeOf
    ) =>
        needs
            .Select(n => (Need: n, Mount: mountOf(n.Path)))
            // A path whose disk can't be found is grouped on its own.
            .GroupBy(x => x.Mount?.DeviceId ?? "?" + x.Need.Path)
            .Select(g =>
            {
                var first = g.First();
                return new DiskNeed(
                    first.Mount?.MountPoint ?? first.Need.Path,
                    first.Mount?.FsType,
                    g.Sum(x => x.Need.Bytes),
                    freeOf(first.Need.Path),
                    g.Select(x => x.Need.Label).ToList()
                );
            })
            .ToList();

    /// <summary>
    /// Pairs of folders that are the same or inside one another. The engine cleans and
    /// relinks these folders, so a nested layout can delete one tree while installing another.
    /// </summary>
    public static IReadOnlyList<string> FindOverlaps(InstallFolders folders)
    {
        (string Label, string Path)[] all =
        [
            ("Anomaly", folders.Anomaly),
            ("GAMMA", folders.Gamma),
            ("cache", folders.Cache),
        ];
        var problems = new List<string>();
        for (var i = 0; i < all.Length; i++)
        {
            for (var j = i + 1; j < all.Length; j++)
            {
                var (a, b) = (all[i], all[j]);
                if (!Path.IsPathRooted(a.Path) || !Path.IsPathRooted(b.Path))
                {
                    continue;
                }
                var pa = Normalize(a.Path);
                var pb = Normalize(b.Path);
                if (pa == pb)
                {
                    problems.Add($"The {a.Label} and {b.Label} folders are the same folder. Each needs its own.");
                }
                else if (IsInside(pb, pa))
                {
                    problems.Add($"The {b.Label} folder is inside the {a.Label} folder. Keep the three folders side by side.");
                }
                else if (IsInside(pa, pb))
                {
                    problems.Add($"The {a.Label} folder is inside the {b.Label} folder. Keep the three folders side by side.");
                }
            }
        }
        return problems;
    }

    /// <summary>A warning when <paramref name="mount"/> is a Windows filesystem, else null.</summary>
    public static string? FilesystemWarning(MountInfo mount) =>
        UnreliableFilesystems.TryGetValue(mount.FsType, out var name)
            ? $"{InstallText.HomeRelative(mount.MountPoint)} is {name} drive. Proton can't run games from NTFS/exFAT reliably, so install to a Linux drive (ext4, btrfs or xfs)."
            : null;

    /// <summary>Reasons <paramref name="p"/>'s folders can't be installed to; empty when they can.</summary>
    public static IReadOnlyList<string> Validate(CliProfile p)
    {
        var problems = new List<string>();
        if (p.InvalidPathFields() is { Count: > 0 } bad)
        {
            problems.Add($"{string.Join(", ", bad)} must be a full folder path, starting with /. Fix it in Settings.");
        }
        problems.AddRange(FindOverlaps(InstallFolders.Of(p)));
        if (!CliProfile.IsValidMo2ProfileName(p.Mo2Profile))
        {
            problems.Add($"\"{p.Mo2Profile}\" can't be a Mod Organizer profile name. Pick a name without slashes in Settings.");
        }
        return problems;
    }

    /// <summary>
    /// The full check: folder layout, free space per disk and filesystem warnings. With
    /// <paramref name="measureExisting"/>, folders that already exist are measured so a
    /// reinstall only needs the difference.
    /// </summary>
    public async Task<DiskPreflightResult> CheckAsync(
        CliProfile p,
        bool minimal,
        bool measureExisting,
        CancellationToken ct
    )
    {
        var problems = Validate(p);
        if (problems.Count > 0)
        {
            return new DiskPreflightResult(problems, [], []);
        }
        var folders = InstallFolders.Of(p);
        var existing = new Dictionary<string, long>(StringComparer.Ordinal);
        if (measureExisting)
        {
            foreach (var path in new[] { folders.Anomaly, folders.Gamma, folders.Cache })
            {
                existing[path] = Directory.Exists(path) ? await disk.GetDirectorySizeAsync(path, ct) : 0;
            }
        }
        var needs = Estimate(folders, minimal, path => existing.GetValueOrDefault(path));
        var mounts = new Dictionary<string, MountInfo?>(StringComparer.Ordinal);
        MountInfo? MountOf(string path) => mounts.TryGetValue(path, out var m) ? m : mounts[path] = disk.GetMount(path);
        var disks = GroupByDisk(needs, MountOf, disk.GetFreeBytes);
        var warnings = needs
            .Select(n => MountOf(n.Path))
            .OfType<MountInfo>()
            .DistinctBy(m => m.DeviceId)
            .Select(FilesystemWarning)
            .OfType<string>()
            .ToList();
        return new DiskPreflightResult([], disks, warnings);
    }

    /// <summary>"Only 80.2 GB free on /home; GAMMA needs about 140 GB."</summary>
    public static string DescribeShortfall(DiskNeed d) =>
        $"Only {DiskInfoService.FormatBytes(d.FreeBytes ?? 0)} free on {InstallText.HomeRelative(d.MountPoint)}; GAMMA needs about {InstallText.RoundedGigabytes(d.RequiredBytes)} there.";

    private static FolderNeed Need(string label, string path, long estimate, Func<string, long> existingBytes) =>
        new(label, path, Math.Max(0, estimate - existingBytes(path)));

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool IsInside(string child, string parent) =>
        child.StartsWith(parent == "/" ? parent : parent + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}
