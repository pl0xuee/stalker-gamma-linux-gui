using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using StalkerGamma.Gui.Controls;

namespace StalkerGamma.Gui.Services;

/// <summary>The filesystem a path lives on.</summary>
/// <param name="DeviceId">"major:minor": two paths with the same id are on the same disk.</param>
public sealed record MountInfo(string MountPoint, string FsType, string DeviceId);

/// <summary>Free space, filesystems and folder sizes, for paths that may not exist yet.</summary>
public sealed class DiskInfoService
{
    public static readonly TimeSpan SizeCacheLifetime = TimeSpan.FromMinutes(10);

    public DiskInfoService()
        : this("/proc/self/mountinfo", TimeProvider.System) { }

    internal DiskInfoService(string mountInfoPath, TimeProvider time)
    {
        _mountInfoPath = mountInfoPath;
        _time = time;
    }

    /// <summary>
    /// Bytes free for this user where <paramref name="path"/> is or would be created, or null
    /// when no part of it exists.
    /// </summary>
    public long? GetFreeBytes(string path)
    {
        var existing = NearestExisting(path);
        if (existing is null)
        {
            return null;
        }
        try
        {
            return new DriveInfo(existing).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The mount <paramref name="path"/> is (or would be) on, or null when unknown.</summary>
    public MountInfo? GetMount(string path)
    {
        var existing = NearestExisting(path);
        if (existing is null)
        {
            return null;
        }
        string text;
        try
        {
            text = File.ReadAllText(_mountInfoPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return FindMount(text, ResolveLinks(existing));
    }

    /// <summary>
    /// Total size of the files under <paramref name="path"/> (0 when it doesn't exist).
    /// Remembered for <see cref="SizeCacheLifetime"/>; symlinked folders aren't followed.
    /// </summary>
    public Task<long> GetDirectorySizeAsync(string path, CancellationToken ct)
    {
        var key = Path.GetFullPath(path);
        if (_sizes.TryGetValue(key, out var cached) && _time.GetUtcNow() - cached.At < SizeCacheLifetime)
        {
            return Task.FromResult(cached.Size);
        }
        return Task.Run(
            () =>
            {
                var size = Measure(key, ct);
                _sizes[key] = (_time.GetUtcNow(), size);
                return size;
            },
            ct
        );
    }

    /// <summary>Forgets remembered sizes, e.g. after an install changed them.</summary>
    public void InvalidateSizes() => _sizes.Clear();

    /// <summary>"38.6 GB": binary units, one decimal from KB up.</summary>
    public static string FormatBytes(long bytes) => ProgressText.Bytes(bytes);

    /// <summary>
    /// Below this, free space shows as a problem on every page: updates and Proton's shader cache
    /// need room to grow.
    /// </summary>
    public const long LowFreeSpaceBytes = 20L * 1024 * 1024 * 1024;

    /// <summary>The entry of /proc/self/mountinfo <paramref name="text"/> with the longest mount point containing <paramref name="path"/>.</summary>
    internal static MountInfo? FindMount(string text, string path)
    {
        MountInfo? best = null;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (ParseLine(line) is not { } mount || !Contains(mount.MountPoint, path))
            {
                continue;
            }
            // Later lines are mounted on top of earlier ones at the same point.
            if (best is null || mount.MountPoint.Length >= best.MountPoint.Length)
            {
                best = mount;
            }
        }
        return best;
    }

    // "36 35 98:0 /mnt1 /mnt/parent rw,noatime master:1 - ext3 /dev/root rw,errors=continue"
    internal static MountInfo? ParseLine(string line)
    {
        var fields = line.Split(' ');
        var separator = Array.IndexOf(fields, "-");
        if (fields.Length < 6 || separator < 6 || separator + 1 >= fields.Length)
        {
            return null;
        }
        return new MountInfo(Unescape(fields[4]), fields[separator + 1], fields[2]);
    }

    private static bool Contains(string mountPoint, string path) =>
        mountPoint == "/"
        || path == mountPoint
        || path.StartsWith(mountPoint + "/", StringComparison.Ordinal);

    // Spaces, tabs, newlines and backslashes in mount points are written as \ooo octal.
    private static string Unescape(string s)
    {
        if (!s.Contains('\\'))
        {
            return s;
        }
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 3 < s.Length && IsOctal(s.AsSpan(i + 1, 3)))
            {
                sb.Append((char)Convert.ToInt32(s.Substring(i + 1, 3), 8));
                i += 3;
            }
            else
            {
                sb.Append(s[i]);
            }
        }
        return sb.ToString();
    }

    private static bool IsOctal(ReadOnlySpan<char> digits)
    {
        foreach (var c in digits)
        {
            if (c is < '0' or > '7')
            {
                return false;
            }
        }
        return true;
    }

    private static string? NearestExisting(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            return null;
        }
        for (var dir = Path.GetFullPath(path); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
        {
            if (Directory.Exists(dir))
            {
                return dir;
            }
        }
        return null;
    }

    // Each component, so ~/Games -> /mnt/games is found on the disk it points to.
    private static string ResolveLinks(string dir)
    {
        var parts = dir.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var current = "/";
        foreach (var part in parts)
        {
            var next = Path.Join(current, part);
            try
            {
                var target = new DirectoryInfo(next).ResolveLinkTarget(returnFinalTarget: true);
                current = target?.FullName ?? next;
            }
            catch (IOException)
            {
                current = next;
            }
        }
        return current.Length > 1 ? current.TrimEnd('/') : current;
    }

    private static long Measure(string path, CancellationToken ct)
    {
        if (!Directory.Exists(path))
        {
            return 0;
        }
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        long total = 0;
        foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", options))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                total += file.Length;
            }
            catch (IOException)
            {
                // Deleted while counting.
            }
        }
        return total;
    }

    private readonly string _mountInfoPath;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, long Size)> _sizes = new();
}
