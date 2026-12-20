using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Stalker.Gamma.GammaInstallerServices;
using Stalker.Gamma.GammaInstallerServices.SpecialRepos;
using Stalker.Gamma.Services;
using Stalker.Gamma.Utilities;
using StalkerGamma.Gui.Services.Desktop;

namespace StalkerGamma.Gui.Services;

public enum ChecksumStatus
{
    /// <summary>Matches the checksum Anomaly ships.</summary>
    Ok,

    /// <summary>Not Anomaly's file but the one the installed Stalker_GAMMA repo replaces it with.</summary>
    ChangedByGamma,

    /// <summary>A file the game edits as it runs, such as fsgame.ltx.</summary>
    ChangedByGame,

    /// <summary>The file exists but couldn't be read, e.g. because the running game has it open.</summary>
    Unreadable,

    Corrupt,

    Missing,
}

/// <param name="Md5">The expected MD5 in lowercase hex.</param>
/// <param name="RelativePath">The path inside the Anomaly folder, with / separators.</param>
/// <param name="FullPath">The path on disk.</param>
public sealed record AnomalyChecksum(string Md5, string RelativePath, string FullPath);

/// <param name="InvalidLines">1-based numbers of the lines that aren't a checksum.</param>
public sealed record AnomalyChecksumList(
    IReadOnlyList<AnomalyChecksum> Checksums,
    IReadOnlyList<int> InvalidLines
);

/// <param name="Error">Why the file couldn't be read, for <see cref="ChecksumStatus.Unreadable"/>.</param>
public sealed record AnomalyFileResult(
    string RelativePath,
    string FullPath,
    ChecksumStatus Status,
    string? Error = null
)
{
    public override string ToString() => FullPath;
}

/// <summary>The outcome of checking every file listed in Anomaly's tools/checksums.md5.</summary>
/// <param name="Total">Files checked.</param>
/// <param name="Ok">Files that match Anomaly's checksum.</param>
/// <param name="Warnings">Things the player should know that didn't stop the check.</param>
public sealed record AnomalyCheckResult(
    int Total,
    int Ok,
    int ChangedByGamma,
    int ChangedByGame,
    IReadOnlyList<AnomalyFileResult> Corrupt,
    IReadOnlyList<AnomalyFileResult> Missing,
    IReadOnlyList<AnomalyFileResult> Unreadable,
    IReadOnlyList<string> Warnings
)
{
    public int FailedCount => Corrupt.Count + Missing.Count + Unreadable.Count;

    public bool Passed => FailedCount == 0;

    /// <summary>Every failed file, corrupt first, then missing, then unreadable.</summary>
    public IEnumerable<AnomalyFileResult> Failures => Corrupt.Concat(Missing).Concat(Unreadable);
}

/// <summary>
/// Anomaly's own files: verify them against the checksums Anomaly ships, purge the shader cache
/// and delete ReShade. The check is ported from stalker-gamma-cli 1.52.0
/// (Commands/Anomaly.cs and Utilities/AnomalyChecksumUtility.cs).
/// </summary>
/// <summary>Anomaly's tools/checksums.md5 is gone; reinstalling Anomaly puts it back.</summary>
public sealed class AnomalyChecksumsMissingException(string path)
    : FileNotFoundException(
        $"{DisplayPath.Tilde(path)} is missing, so Anomaly's files can't be checked. Reinstall Anomaly to get it back.",
        path
    );

public class AnomalyService
{
    /// <summary>
    /// Files the game edits when it runs, by their path inside the Anomaly folder. They can't be
    /// told apart from corrupt ones, so a mismatch isn't a failure.
    /// </summary>
    private static readonly FrozenSet<string> GameEditedFiles = new[]
    {
        // e.g. the $mcmlogs$ folder is added to it
        "fsgame.ltx",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static string GetChecksumsPath(string anomaly) => Path.Join(anomaly, "tools", "checksums.md5");

    /// <summary>
    /// Checks every file in Anomaly's tools/checksums.md5, hashing one file per core at a time.
    /// </summary>
    /// <param name="gamma">
    /// The GAMMA folder, whose Stalker_GAMMA repo tells which files GAMMA replaced. Without it
    /// those files are reported as corrupt.
    /// </param>
    /// <param name="branch">The Stalker_GAMMA branch the profile installs.</param>
    /// <param name="onProgress">Fraction of the files checked, 0 to 1, from a worker thread.</param>
    /// <exception cref="DirectoryNotFoundException">The Anomaly folder doesn't exist.</exception>
    /// <exception cref="AnomalyChecksumsMissingException">Anomaly's checksum list is missing.</exception>
    /// <exception cref="InvalidDataException">The checksum list has no checksums in it.</exception>
    public async Task<AnomalyCheckResult> CheckAsync(
        string anomaly,
        string? gamma = null,
        string? branch = null,
        Action<double>? onProgress = null,
        CancellationToken cancellationToken = default
    )
    {
        if (!Directory.Exists(anomaly))
        {
            throw new DirectoryNotFoundException($"The Anomaly folder {anomaly} doesn't exist.");
        }
        var checksumsPath = GetChecksumsPath(anomaly);
        if (!File.Exists(checksumsPath))
        {
            throw new AnomalyChecksumsMissingException(checksumsPath);
        }

        var list = Parse(anomaly, await File.ReadAllLinesAsync(checksumsPath, cancellationToken));
        if (list.Checksums.Count == 0)
        {
            throw new InvalidDataException($"{checksumsPath} has no checksums in it.");
        }

        var warnings = new List<string>();
        if (list.InvalidLines.Count > 0)
        {
            warnings.Add(
                $"Skipped {Plural(list.InvalidLines.Count, "line")} of checksums.md5 that aren't checksums (line {string.Join(", ", list.InvalidLines.Take(10))}{(list.InvalidLines.Count > 10 ? ", …" : "")})."
            );
        }

        Dictionary<string, string>? gammaPatches = null;
        var patchesUnreadable = false;
        if (gamma is not null)
        {
            try
            {
                gammaPatches = StalkerGammaRepo.GetInstalledAnomalyPatches(gamma, branch ?? "main");
            }
            catch (GitUtilityException e)
            {
                patchesUnreadable = true;
                warnings.Add(
                    $"GAMMA's own copy of its files couldn't be read ({FirstLine(e.InnerException?.Message ?? e.Message)}), so files GAMMA replaces show as corrupt."
                );
            }
        }
        var results = await CheckFilesAsync(list.Checksums, gammaPatches, onProgress, cancellationToken);

        var counts = results.CountBy(r => r.Status).ToDictionary();
        if (
            gamma is not null
            && gammaPatches is null
            && !patchesUnreadable
            && counts.GetValueOrDefault(ChecksumStatus.Corrupt) > 0
            && !Directory.Exists(StalkerGammaRepo.GetRepoPath(gamma))
        )
        {
            warnings.Add(
                "GAMMA's own copy of its files isn't in the downloads folder (a minimal install removes it), so files GAMMA replaces show as corrupt."
            );
        }

        return new AnomalyCheckResult(
            results.Count,
            counts.GetValueOrDefault(ChecksumStatus.Ok),
            counts.GetValueOrDefault(ChecksumStatus.ChangedByGamma),
            counts.GetValueOrDefault(ChecksumStatus.ChangedByGame),
            results.Where(r => r.Status == ChecksumStatus.Corrupt).ToList(),
            results.Where(r => r.Status == ChecksumStatus.Missing).ToList(),
            results.Where(r => r.Status == ChecksumStatus.Unreadable).ToList(),
            warnings
        );
    }

    /// <summary>
    /// Parses md5sum lines, "&lt;md5&gt; *&lt;path&gt;" in binary mode or "&lt;md5&gt;  &lt;path&gt;"
    /// in text mode, with \ or / separators. Blank lines are ignored.
    /// </summary>
    public static AnomalyChecksumList Parse(string anomaly, IEnumerable<string> lines)
    {
        var checksums = new List<AnomalyChecksum>();
        var invalidLines = new List<int>();
        var lineNumber = 0;
        foreach (var rawLine in lines)
        {
            lineNumber++;
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var space = line.IndexOfAny([' ', '\t']);
            var path = space < 0 ? "" : line[(space + 1)..].TrimStart();
            if (path.StartsWith('*'))
            {
                path = path[1..];
            }
            path = path.Replace('\\', '/');
            var md5 = space < 0 ? line : line[..space];
            if (md5.Length != 32 || !md5.All(char.IsAsciiHexDigit) || path.Length == 0)
            {
                invalidLines.Add(lineNumber);
                continue;
            }

            checksums.Add(
                new AnomalyChecksum(
                    md5.ToLowerInvariant(),
                    path,
                    Path.GetFullPath(Path.Join(anomaly, path.Replace('/', Path.DirectorySeparatorChar)))
                )
            );
        }
        return new AnomalyChecksumList(checksums, invalidLines);
    }

    /// <summary>
    /// Hashes the files one per core at a time, in the order they're listed, and reports each
    /// file's status in that order.
    /// </summary>
    /// <param name="gammaPatches">
    /// The git blob ids of the files GAMMA replaces Anomaly's with, keyed by their path inside the
    /// Anomaly folder with / separators. A file that matches one is changed by GAMMA, not corrupt.
    /// </param>
    internal static async Task<List<AnomalyFileResult>> CheckFilesAsync(
        IReadOnlyList<AnomalyChecksum> checksums,
        IReadOnlyDictionary<string, string>? gammaPatches,
        Action<double>? onProgress,
        CancellationToken cancellationToken
    )
    {
        // MD5 is the bottleneck on an SSD, so keep every core busy; SemaphoreSlim releases its
        // waiters in order, so awaiting the tasks in order gives each result about when it's ready.
        using var throttle = new SemaphoreSlim(Environment.ProcessorCount);
        var tasks = checksums
            .Select(x => CheckFileAsync(x, gammaPatches, throttle, cancellationToken))
            .ToList();
        var results = new List<AnomalyFileResult>(tasks.Count);
        try
        {
            foreach (var task in tasks)
            {
                results.Add(await task);
                onProgress?.Invoke((double)results.Count / tasks.Count);
            }
        }
        catch
        {
            // Don't leave hashes running against a disposed semaphore.
            await Task.WhenAll(tasks.Select(t => t.ContinueWith(_ => { }, TaskScheduler.Default)));
            throw;
        }
        return results;
    }

    private static async Task<AnomalyFileResult> CheckFileAsync(
        AnomalyChecksum checksum,
        IReadOnlyDictionary<string, string>? gammaPatches,
        SemaphoreSlim throttle,
        CancellationToken cancellationToken
    )
    {
        await throttle.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(checksum.FullPath))
            {
                return Result(ChecksumStatus.Missing);
            }

            var md5 = await HashUtils.HashFile(
                checksum.FullPath,
                HashAlgorithmName.MD5,
                cancellationToken: cancellationToken
            );
            if (string.Equals(md5, checksum.Md5, StringComparison.OrdinalIgnoreCase))
            {
                return Result(ChecksumStatus.Ok);
            }

            // GAMMA's files are in git, which identifies them by their blob id instead of an MD5.
            var changedByGamma =
                gammaPatches?.TryGetValue(checksum.RelativePath, out var blobId) == true
                && string.Equals(
                    await HashUtils.GitBlobIdAsync(checksum.FullPath, cancellationToken),
                    blobId,
                    StringComparison.OrdinalIgnoreCase
                );
            return Result(
                changedByGamma ? ChecksumStatus.ChangedByGamma
                    : GameEditedFiles.Contains(checksum.RelativePath) ? ChecksumStatus.ChangedByGame
                    : ChecksumStatus.Corrupt
            );
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Result(ChecksumStatus.Unreadable, e.Message);
        }
        finally
        {
            throttle.Release();
        }

        AnomalyFileResult Result(ChecksumStatus status, string? error = null) =>
            new(checksum.RelativePath, checksum.FullPath, status, error);
    }

    /// <summary>
    /// One line for the result: "All 1,234 files OK (12 changed by GAMMA, 1 changed by the game)"
    /// or "3 of 1,234 files failed: 2 corrupt, 1 missing".
    /// </summary>
    public static string Summarize(AnomalyCheckResult r)
    {
        var changed = Join(
            (r.ChangedByGamma, "changed by GAMMA"),
            (r.ChangedByGame, "changed by the game")
        );
        if (r.Passed)
        {
            var all = $"All {Number(r.Total)} files OK";
            return changed.Length > 0 ? $"{all} ({changed})" : all;
        }
        var breakdown = Join(
            (r.Corrupt.Count, "corrupt"),
            (r.Missing.Count, "missing"),
            (r.Unreadable.Count, "unreadable")
        );
        return $"{Number(r.FailedCount)} of {Number(r.Total)} files failed: {breakdown}";
    }

    /// <summary>What to do about a failed check, or null when it passed.</summary>
    public static string? NextStep(AnomalyCheckResult r) =>
        r.Passed ? null
        : r.Corrupt.Count == 0 && r.Missing.Count == 0
            ? "The game or another program has them open. Close the game and try again."
        : r.Unreadable.Count > 0
            ? "Close the game and try again. If files are still corrupt or missing, reinstall Anomaly to replace them."
        : "Reinstall Anomaly to replace them. Your saves aren't touched.";

    /// <summary>Delegates to the engine's ShaderCache (upstream's purge-shader-cache).</summary>
    public bool PurgeShaderCache(string anomaly) => ShaderCache.Delete(anomaly);

    /// <summary>
    /// Delegates to the engine's ReshadeFiles (upstream's delete-reshade): keeps going past a file
    /// that can't be deleted, then throws listing what's left, e.g. because the game has it open.
    /// </summary>
    public List<string> DeleteReshade(string anomaly)
    {
        var binDir = Path.Join(anomaly, "bin");
        if (!Directory.Exists(binDir))
        {
            return [];
        }
        var result = ReshadeFiles.Delete(binDir);
        var deleted = result.Deleted.Select(x => Path.GetFileName(x)).ToList();
        if (result.Failed.Count > 0)
        {
            throw new IOException(
                (deleted.Count > 0 ? $"deleted {string.Join(", ", deleted)}, but " : "")
                    + $"couldn't delete {string.Join(", ", result.Failed.Select(x => $"{Path.GetFileName(x.Path)} ({x.Error.Message})"))}. Close the game and Mod Organizer, then try again."
            );
        }
        return deleted;
    }

    private static string Join(params (int Count, string Label)[] parts) =>
        string.Join(", ", parts.Where(p => p.Count > 0).Select(p => $"{Number(p.Count)} {p.Label}"));

    private static string Number(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    private static string Plural(int n, string noun) => n == 1 ? $"1 {noun}" : $"{Number(n)} {noun}s";

    private static string FirstLine(string s) => s.Split('\n', 2)[0].Trim();
}
