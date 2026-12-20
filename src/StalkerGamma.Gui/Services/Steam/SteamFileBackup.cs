using System;
using System.IO;
using System.Linq;

namespace StalkerGamma.Gui.Services.Steam;

/// <summary>Copies a Steam file into a backups folder beside it before the app rewrites it.</summary>
public static class SteamFileBackup
{
    /// <summary>
    /// Copies <paramref name="path"/> to <c>backups/{prefix}_{unix ms}.bak</c> next to it and
    /// deletes all but the newest <paramref name="keep"/>. Returns the backup's path.
    /// </summary>
    public static string Rotate(string path, string prefix, int keep = 5)
    {
        var dir = Path.Join(Path.GetDirectoryName(path), "backups");
        Directory.CreateDirectory(dir);
        var existing = new DirectoryInfo(dir).GetFiles($"{prefix}_*.bak");
        // Two writes in the same millisecond (setup then a quick remove) must not overwrite
        // or sort before the newest backup, so the stamp always moves past it.
        var newest = existing
            .Select(f => long.TryParse(Path.GetFileNameWithoutExtension(f.Name)[(prefix.Length + 1)..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();
        var stamp = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), newest + 1);
        var backup = Path.Join(dir, $"{prefix}_{stamp}.bak");
        File.Copy(path, backup);

        // Fixed-width millisecond stamps sort by name; older second-precision names sort first.
        foreach (
            var stale in new DirectoryInfo(dir)
                .GetFiles($"{prefix}_*.bak")
                .OrderByDescending(f => f.Name, StringComparer.Ordinal)
                .Skip(keep)
        )
        {
            stale.Delete();
        }
        return backup;
    }
}
