using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// Crash-safe file writes: stage to a temp file on the same filesystem, flush to disk,
/// then atomically rename over the target. A power loss (which bricked this repo once)
/// leaves either the old file or the new one intact — never a truncated file. Steam's
/// config.vdf/shortcuts.vdf and settings.json are all master-state files where a partial
/// write is silently discarded and loses unrelated data.
/// </summary>
public static class AtomicFile
{
    public static void WriteAllText(string path, string contents)
    {
        var target = ResolveTarget(path);
        var tmp = TempPathFor(target);
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(fs))
            {
                writer.Write(contents);
                writer.Flush();
                fs.Flush(flushToDisk: true);
            }
            Commit(tmp, target);
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    public static void WriteAllBytes(string path, byte[] bytes)
    {
        var target = ResolveTarget(path);
        var tmp = TempPathFor(target);
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes);
                fs.Flush(flushToDisk: true);
            }
            Commit(tmp, target);
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    public static async Task WriteAllTextAsync(
        string path,
        string contents,
        CancellationToken ct = default
    )
    {
        var target = ResolveTarget(path);
        var tmp = TempPathFor(target);
        try
        {
            await using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await using (var writer = new StreamWriter(fs))
            {
                await writer.WriteAsync(contents.AsMemory(), ct);
                await writer.FlushAsync(ct);
                fs.Flush(flushToDisk: true);
            }
            Commit(tmp, target);
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    /// <summary>
    /// Write through symlinks (e.g. a stow-managed settings.json): renaming over the link
    /// itself would silently replace it with a regular file.
    /// </summary>
    private static string ResolveTarget(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (fi.LinkTarget is not null)
            {
                return fi.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Unresolvable link: fall back to the given path.
        }
        return path;
    }

    // Unique per write so overlapping saves can't trample each other's staging file.
    private static string TempPathFor(string target) =>
        Path.Join(
            Path.GetDirectoryName(target),
            $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp"
        );

    private static void Commit(string tmp, string target)
    {
        // Keep the original permissions (the temp file gets the umask default).
        if (!OperatingSystem.IsWindows() && File.Exists(target))
        {
            try
            {
                File.SetUnixFileMode(tmp, File.GetUnixFileMode(target));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // best effort
            }
        }
        File.Move(tmp, target, overwrite: true);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // best effort
        }
    }
}
