using System;
using System.IO;

namespace StalkerGamma.Gui.Utilities;

/// <summary>
/// Deletes a folder the player asked to remove (a mod, an MO2 profile) without reaching through
/// symlinks: mod authors often link a working copy into GAMMA's mods folder.
/// </summary>
public static class FolderRemoval
{
    /// <summary>Where the symlink at <paramref name="dir"/> points, or null when it's a real folder.</summary>
    public static string? LinkTarget(string dir) => new DirectoryInfo(dir).ResolveLinkTarget(false)?.FullName;

    /// <summary>
    /// Removes only the link when <paramref name="dir"/> is a symlink. Otherwise deletes the folder
    /// and everything in it, first giving the owner write access to every real folder inside.
    /// </summary>
    public static void Delete(string dir)
    {
        var info = new DirectoryInfo(dir);
        if (info.LinkTarget is not null)
        {
            File.Delete(dir);
            return;
        }
        MakeDeletable(info);
        info.Delete(recursive: true);
    }

    // Unlinking a file needs write access to its folder, not to the file. Only the owner's bits
    // are added, and links inside are skipped (the recursive delete unlinks them without
    // following), so nothing outside the folder changes.
    private static void MakeDeletable(DirectoryInfo dir)
    {
        const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        if (!OperatingSystem.IsWindows() && (dir.UnixFileMode & owner) != owner)
        {
            dir.UnixFileMode |= owner;
        }
        foreach (var sub in dir.EnumerateDirectories())
        {
            if (sub.LinkTarget is null)
            {
                MakeDeletable(sub);
            }
        }
    }
}
