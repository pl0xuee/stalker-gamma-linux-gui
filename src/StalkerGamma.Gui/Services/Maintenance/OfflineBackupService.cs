using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Stalker.Gamma.GammaInstallerServices.SpecialRepos;
using Stalker.Gamma.Services;
using Stalker.Gamma.Utilities;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services.Maintenance;

/// <param name="Path">The archive.</param>
/// <param name="Files">Number of files in it.</param>
/// <param name="Bytes">Size of the files in it.</param>
public sealed record OfflineArchiveResult(string Path, int Files, long Bytes);

/// <summary>An offline archive can't be made; the message says why, for the player.</summary>
public sealed class OfflineArchiveException(string message) : Exception(message);

/// <summary>
/// Packs the download cache and the profile's addon and mod lists into one tar file that an
/// offline install can use without internet. Ported from stalker-gamma-cli 1.52.0's cache backup
/// (Commands/Cache.cs and Utilities/OfflineBackupUtility.cs), laid out like the Create Offline
/// Install wiki page's <c>tar -cvf archive.tar ./cache/ -C ./gamma/profiles/G.A.M.M.A modlist.txt modpack_maker_list.txt</c>.
/// </summary>
public static partial class OfflineBackupService
{
    public const string PatchNotesFileName = "Patchnotes.md";
    public const string ModPackMakerListFileName = "modpack_maker_list.txt";
    public const string ModListFileName = "modlist.txt";
    private const string CacheFolder = "cache";
    private const string PartialExtension = ".partial";

    // A pax header and the padding to 512 bytes is less than this per entry.
    private const long EntryOverhead = 2048;

    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    /// <summary>The bare Stalker_GAMMA repo in the cache, which an offline install extracts GAMMA from.</summary>
    public static string GetStalkerGammaRepoPath(string cache) =>
        Path.Join(cache, $"{StalkerGammaRepo.RepoName}.git");

    /// <summary>Why the profile's cache can't be archived, or null when it can.</summary>
    public static string? CheckSource(CliProfile p)
    {
        if (!Directory.Exists(GetStalkerGammaRepoPath(p.Cache)))
        {
            return "The download cache doesn't have GAMMA's own files, so it can't be installed offline. A minimal install removes them; run a full install without Minimal first.";
        }
        var profileDir = new GammaLayout(p.Gamma).ProfileDir(p.Mo2Profile);
        if (!File.Exists(Path.Join(profileDir, ModPackMakerListFileName)) || !File.Exists(Path.Join(profileDir, ModListFileName)))
        {
            return $"The addon and mod lists from the last install aren't in the {p.Mo2Profile} profile folder. Install GAMMA first, or check the Mod Organizer profile in Settings.";
        }
        return null;
    }

    /// <summary>The GAMMA version in the cache's patch notes, e.g. 0.9.5, or null when it can't be read.</summary>
    public static string? TryGetGammaVersion(string cache, string branch)
    {
        try
        {
            return GitService.ReadRootFile(GetStalkerGammaRepoPath(cache), branch, PatchNotesFileName) is { } notes
                ? ParseGammaVersion(notes)
                : null;
        }
        catch (GitUtilityException)
        {
            // Only the file name has the version; the archive is the same without it.
            return null;
        }
    }

    /// <summary>
    /// The version in the patch notes' first heading that has one, e.g. 0.9.5 from
    /// <c># **GAMMA 0.9.5**</c> or 0.9.4 from <c># **S.T.A.L.K.E.R. G.A.M.M.A. 0.9.4 Patch Notes**</c>.
    /// </summary>
    public static string? ParseGammaVersion(string patchNotes) =>
        patchNotes
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.StartsWith('#'))
            .Select(line => VersionRx().Match(line))
            .FirstOrDefault(match => match.Success)
            ?.Value;

    /// <summary>The wiki's stalker-gamma-cache.yyyy-MM-dd.tar with the GAMMA version in it, e.g. stalker-gamma-0.9.5-cache.2026-12-09.tar.</summary>
    public static string GetFileName(string? gammaVersion, DateTime date) =>
        string.IsNullOrWhiteSpace(gammaVersion)
            ? $"stalker-gamma-cache.{date:yyyy-MM-dd}.tar"
            : $"stalker-gamma-{gammaVersion}-cache.{date:yyyy-MM-dd}.tar";

    /// <summary>Why the archive can't be written to <paramref name="outputPath"/>, or null when it can.</summary>
    /// <param name="bytesNeeded">The archive's size.</param>
    /// <param name="freeBytes">Free space where it's written, null when unknown.</param>
    internal static string? CheckOutput(string outputPath, long bytesNeeded, long? freeBytes)
    {
        if (File.Exists(outputPath) || Directory.Exists(outputPath))
        {
            return $"{Path.GetFileName(outputPath)} already exists. Choose another name, or delete the old archive first.";
        }
        if (freeBytes is { } free && free < bytesNeeded)
        {
            return $"There isn't enough free space in {Path.GetDirectoryName(outputPath)}: the archive needs {DiskInfoService.FormatBytes(bytesNeeded)} and {DiskInfoService.FormatBytes(free)} is free. Choose a folder on another drive.";
        }
        return null;
    }

    /// <summary>
    /// Writes the archive to <paramref name="outputPath"/>, with a .partial extension until it's
    /// done so a failed or cancelled archive never looks finished; it's deleted then.
    /// </summary>
    /// <param name="progress">Fraction of the bytes written, 0 to 1, from a worker thread.</param>
    /// <exception cref="OfflineArchiveException">The cache can't be archived, the file exists or it wouldn't fit.</exception>
    public static Task<OfflineArchiveResult> CreateAsync(
        CliProfile p,
        string outputPath,
        Action<double>? progress,
        CancellationToken ct
    ) => Task.Run(() => Create(p, Path.GetFullPath(outputPath), progress, ct), ct);

    private static OfflineArchiveResult Create(CliProfile p, string outputPath, Action<double>? progress, CancellationToken ct)
    {
        if (CheckSource(p) is { } problem)
        {
            throw new OfflineArchiveException(problem);
        }
        var cacheRoot = Path.GetFullPath(p.Cache);
        var profileDir = new GammaLayout(p.Gamma).ProfileDir(p.Mo2Profile);
        var partialPath = outputPath + PartialExtension;
        // The archive may be written into the cache folder, and mustn't pack itself.
        var excluded = new HashSet<string>(PathComparer) { outputPath, partialPath };
        var entries = new DirectoryInfo(cacheRoot)
            .EnumerateFileSystemInfos(
                "*",
                new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    // The defaults skip hidden files, which are dotfiles on Linux.
                    AttributesToSkip = 0,
                }
            )
            .Where(x => !excluded.Contains(x.FullName))
            .Select(x => (Info: x, Name: ToEntryName(cacheRoot, x)))
            .OrderBy(x => x.Name, StringComparer.Ordinal)
            .ToList();
        var lists = new[] { ModPackMakerListFileName, ModListFileName }
            .Select(name => new FileInfo(Path.Join(profileDir, name)))
            .ToList();
        var totalBytes = entries.Sum(x => IsRegularFile(x.Info) ? ((FileInfo)x.Info).Length : 0) + lists.Sum(x => x.Length);

        var outputDir = Path.GetDirectoryName(outputPath)!;
        Directory.CreateDirectory(outputDir);
        if (CheckOutput(outputPath, totalBytes + (entries.Count + lists.Count + 1) * EntryOverhead, DiskSpace.GetFreeBytes(outputDir)) is { } outputProblem)
        {
            throw new OfflineArchiveException(outputProblem);
        }

        long written = 0;
        void OnRead(int bytes)
        {
            written += bytes;
            progress?.Invoke(totalBytes == 0 ? 1 : Math.Min(1, (double)written / totalBytes));
        }

        try
        {
            using (var stream = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 1024 * 1024))
            using (var writer = new TarWriter(stream, TarEntryFormat.Pax))
            {
                // Written by hand, since the cache folder may be a link to the real one.
                writer.WriteEntry(
                    new PaxTarEntry(TarEntryType.Directory, $"{CacheFolder}/")
                    {
                        ModificationTime = Directory.GetLastWriteTimeUtc(cacheRoot),
                        Mode = DirectoryMode,
                    }
                );
                foreach (var (info, name) in entries)
                {
                    ct.ThrowIfCancellationRequested();
                    WriteEntry(writer, info, name, OnRead, ct);
                }
                foreach (var list in lists)
                {
                    WriteEntry(writer, list, list.Name, OnRead, ct);
                }
            }
            File.Move(partialPath, outputPath);
        }
        catch
        {
            File.Delete(partialPath);
            throw;
        }

        progress?.Invoke(1);
        return new OfflineArchiveResult(outputPath, entries.Count(x => IsRegularFile(x.Info)) + lists.Count, totalBytes);
    }

    /// <summary>Regular files are written with their reads counted for progress; folders and links as they are.</summary>
    private static void WriteEntry(TarWriter writer, FileSystemInfo info, string name, Action<int> onRead, CancellationToken ct)
    {
        if (!IsRegularFile(info))
        {
            writer.WriteEntry(info.FullName, info is DirectoryInfo ? $"{name}/" : name);
            return;
        }

        using var data = new CountingReadStream(
            new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1024 * 1024, FileOptions.SequentialScan),
            onRead,
            ct
        );
        var entry = new PaxTarEntry(TarEntryType.RegularFile, name)
        {
            // A full install skips extracting cache files whose size and modified time match.
            ModificationTime = info.LastWriteTimeUtc,
            DataStream = data,
        };
        if (!OperatingSystem.IsWindows())
        {
            entry.Mode = File.GetUnixFileMode(info.FullName);
        }
        writer.WriteEntry(entry);
    }

    private static bool IsRegularFile(FileSystemInfo info) => info is FileInfo && info.LinkTarget is null;

    private static string ToEntryName(string cacheRoot, FileSystemInfo info) =>
        $"{CacheFolder}/{Path.GetRelativePath(cacheRoot, info.FullName).Replace('\\', '/')}";

    private const UnixFileMode DirectoryMode =
        UnixFileMode.UserRead
        | UnixFileMode.UserWrite
        | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead
        | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead
        | UnixFileMode.OtherExecute;

    [GeneratedRegex(@"(?<![\d.])\d+(?:\.\d+)+[a-z]?(?!\w|\.\d)", RegexOptions.IgnoreCase)]
    private static partial Regex VersionRx();

    /// <summary>Passes reads through to a file, counting the bytes read and stopping when cancelled.</summary>
    private sealed class CountingReadStream(Stream inner, Action<int> onRead, CancellationToken ct) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            ct.ThrowIfCancellationRequested();
            var read = inner.Read(buffer);
            if (read > 0)
            {
                onRead(read);
            }
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void Flush() { }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
