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
        var stamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string backup;
        // Two writes in the same millisecond (setup then a quick remove) must not overwrite
        // the older backup; bumping the stamp keeps the names in time order.
        while (File.Exists(backup = Path.Join(dir, $"{prefix}_{stamp}.bak")))
        {
            stamp++;
        }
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
