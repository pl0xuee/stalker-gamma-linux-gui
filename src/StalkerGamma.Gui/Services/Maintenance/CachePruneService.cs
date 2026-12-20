using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Stalker.Gamma.Factories;
using Stalker.Gamma.GammaInstallerServices;
using Stalker.Gamma.GammaInstallerServices.SpecialRepos;
using Stalker.Gamma.Models;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services.Maintenance;

/// <summary>An archive in the download cache that no addon in the current GAMMA list uses.</summary>
public sealed record OutdatedArchive(string Path, string Name, long SizeBytes, DateTime LastWriteTime);

/// <summary>
/// Finds and deletes download cache archives that the current GAMMA addon list no longer uses,
/// e.g. older versions of updated addons. Ported from stalker-gamma-cli 1.52.0's cache prune
/// (Commands/Cache.cs), including keeping update apply's *.applied-commit files.
/// </summary>
public sealed class CachePruneService
{
    /// <summary>Anomaly's archives, which the install needs but no addon names, by part of their name.</summary>
    public static readonly IReadOnlyList<string> KeptArchiveNames = ["Anomaly-1.5.3-Full.2.7z", "Anomaly-1.5.3-Full.mt-mx5.7z"];

    /// <summary>
    /// Archives the install itself needs: Anomaly's and Mod Organizer's. Mod Organizer's are kept
    /// whatever their version; they're small, and deleting one the install still wants means
    /// downloading it again.
    /// </summary>
    public static bool IsKept(string fileName) =>
        KeptArchiveNames.Any(kept => fileName.Contains(kept, StringComparison.Ordinal))
        || (fileName.StartsWith("ModOrganizer.", StringComparison.Ordinal) && fileName.EndsWith(".7z", StringComparison.OrdinalIgnoreCase));

    // Same as the engine: a Linux file system tells names apart by case.
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    /// <summary>
    /// Downloads the profile's addon list and returns the cache archives none of its addons use.
    /// Needs a DI scope with the engine's services.
    /// </summary>
    /// <exception cref="PruneException">The list doesn't name every addon's archive, so nothing can be safely chosen.</exception>
    public async Task<IReadOnlyList<OutdatedArchive>> FindOutdatedAsync(IServiceProvider sp, CliProfile p, CancellationToken ct)
    {
        var listText = await sp.GetRequiredService<IGetStalkerModsFromApi>().GetModsAsync(p.ModPackMakerUrl, ct);
        var factory = sp.GetRequiredService<IDownloadableRecordFactory>();
        var records = sp.GetRequiredService<IModListRecordFactory>()
            .Create(listText)
            .Select(rec => factory.TryCreate(p.Gamma, rec, out var record) ? record : null)
            .OfType<IDownloadableRecord>()
            .ToList();
        ct.ThrowIfCancellationRequested();
        return SelectOutdated(
            new GammaLayout(p.Gamma).DownloadsDir,
            records,
            r => factory.CreateGroupedDownloadableRecords(r)
        );
    }

    /// <summary>
    /// The files in <paramref name="downloadsDir"/> that aren't the archive of any of
    /// <paramref name="records"/>, the archives the install itself needs, or update apply's
    /// record of the commits it installed. Folders, such as the GAMMA git repos, are never chosen.
    /// </summary>
    /// <param name="group">
    /// The engine's grouping, which gives GitHub archives that share a name the names they're
    /// downloaded as.
    /// </param>
    /// <exception cref="PruneException">A record has no archive name.</exception>
    internal static List<OutdatedArchive> SelectOutdated(
        string downloadsDir,
        IList<IDownloadableRecord> records,
        Func<IList<IDownloadableRecord>, IEnumerable<IDownloadableRecord>> group
    )
    {
        // Records without a zip name only learn their archive's name from ModDB while
        // downloading, so it can't be told whether any archive in the cache is still theirs.
        var unnamed = records.Where(r => string.IsNullOrWhiteSpace(r.ArchiveName)).Select(r => r.Name).ToList();
        if (unnamed.Count > 0)
        {
            throw new PruneException(
                $"The GAMMA addon list doesn't name the archive of {Names(unnamed)}, so it can't be told which archives are outdated. Nothing was deleted."
            );
        }
        if (!Directory.Exists(downloadsDir))
        {
            return [];
        }

        var used = group(records).Select(r => Path.GetFullPath(r.DownloadPath)).ToHashSet(PathComparer);
        return new DirectoryInfo(downloadsDir)
            .GetFiles()
            .Where(f => !IsKept(f.Name))
            .Where(f => !f.Name.EndsWith(UpdateSpecialRepoRecord.AppliedCommitExtension, StringComparison.OrdinalIgnoreCase))
            .Where(f => !used.Contains(Path.GetFullPath(f.FullName)))
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => new OutdatedArchive(f.FullName, f.Name, f.Length, f.LastWriteTime))
            .ToList();
    }

    /// <summary>
    /// Deletes the archives, skipping any that are already gone, and keeps going past one that
    /// can't be deleted.
    /// </summary>
    /// <returns>The bytes freed and the archives that couldn't be deleted, with why.</returns>
    public Task<PruneResult> DeleteAsync(IReadOnlyList<OutdatedArchive> archives, CancellationToken ct) =>
        Task.Run(
            () =>
            {
                long freed = 0;
                var deleted = 0;
                var failed = new List<(OutdatedArchive, string)>();
                foreach (var archive in archives)
                {
                    ct.ThrowIfCancellationRequested();
                    if (IsKept(archive.Name))
                    {
                        continue;
                    }
                    try
                    {
                        if (File.Exists(archive.Path))
                        {
                            File.Delete(archive.Path);
                            freed += archive.SizeBytes;
                            deleted++;
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        failed.Add((archive, e.Message));
                    }
                }
                return new PruneResult(deleted, freed, failed);
            },
            ct
        );

    private static string Names(List<string> names) =>
        names.Count <= 3 ? string.Join(", ", names) : $"{string.Join(", ", names.Take(3))} and {names.Count - 3} more";
}

/// <param name="Failed">Archives that couldn't be deleted, with the reason.</param>
public sealed record PruneResult(int Deleted, long FreedBytes, IReadOnlyList<(OutdatedArchive Archive, string Error)> Failed);

/// <summary>Outdated archives can't be safely chosen; the message says why, for the player.</summary>
public sealed class PruneException(string message) : Exception(message);
