using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Stalker.Gamma.Factories;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services.Maintenance;

/// <summary>A cached addon archive whose checksum doesn't match the one ModDB lists for it.</summary>
public sealed record DamagedArchive(string Path, string Name, string ExpectedMd5, string ActualMd5);

/// <summary>Where a GAMMA check is, for its progress bar.</summary>
/// <param name="BytesDone">Bytes of the cached archives hashed so far.</param>
/// <param name="CurrentItem">The archive being hashed.</param>
public sealed record GammaHealthProgress(int ArchivesDone, int ArchivesTotal, long BytesDone, long BytesTotal, string? CurrentItem);

/// <summary>The outcome of <see cref="GammaHealthService.CheckAsync"/>.</summary>
/// <param name="EnabledMods">Enabled mods in the profile's mod list, separators not counted.</param>
/// <param name="MissingModFolders">Enabled mods with no folder in the mods folder.</param>
/// <param name="ArchivesChecked">Cached ModDB archives whose checksum was compared.</param>
/// <param name="ArchivesNotCached">Archives in the addon list that aren't in the cache, e.g. removed to free space. Not a fault: an install downloads them again.</param>
/// <param name="GamePath">Mod Organizer's game folder as stored, null when ModOrganizer.ini or the key is missing.</param>
/// <param name="ExpectedGamePath">The Anomaly folder in the form Mod Organizer stores it.</param>
/// <param name="Warnings">Parts that couldn't be checked, and why.</param>
public sealed record GammaHealthReport(
    int EnabledMods,
    IReadOnlyList<string> MissingModFolders,
    int ArchivesChecked,
    int ArchivesNotCached,
    IReadOnlyList<DamagedArchive> DamagedArchives,
    bool IniFound,
    string? GamePath,
    string ExpectedGamePath,
    bool Mo2ExeFound,
    bool AnomalyExeFound,
    IReadOnlyList<string> Warnings
)
{
    public bool GamePathWrong => IniFound && !GammaHealthService.SameGamePath(GamePath, ExpectedGamePath);

    public bool ProgramsMissing => !Mo2ExeFound || !AnomalyExeFound;

    public int ProblemCount =>
        MissingModFolders.Count + DamagedArchives.Count + (GamePathWrong ? 1 : 0) + (Mo2ExeFound ? 0 : 1) + (AnomalyExeFound ? 0 : 1);

    public bool Healthy => ProblemCount == 0;

    /// <summary>A repair has to extract every addon again, not only the ones it downloads.</summary>
    public bool NeedsFullExtract => MissingModFolders.Count > 0 || ProgramsMissing;
}

/// <summary>
/// Checks an installed GAMMA for the faults a player can't see from the launcher: mods the mod
/// list enables that aren't installed, cached archives damaged since they were downloaded, Mod
/// Organizer pointing at the wrong game folder, and missing executables.
/// </summary>
public sealed class GammaHealthService
{
    public const string AnomalyExe = "AnomalyDX11AVX.exe";
    private const string SeparatorSuffix = "_separator";

    /// <summary>
    /// Runs every check. Hashing the cache is most of the time; the rest reads a few files.
    /// </summary>
    /// <param name="onProgress">Called from worker threads as archives are hashed.</param>
    public Task<GammaHealthReport> CheckAsync(CliProfile p, Action<GammaHealthProgress>? onProgress, CancellationToken ct) =>
        Task.Run(
            async () =>
            {
                var layout = new GammaLayout(p.Gamma);
                var warnings = new List<string>();
                var (enabled, missing) = await CheckModFoldersAsync(layout, p.Mo2Profile, warnings);
                var (archives, notCached) = GetCachedArchives(layout, p.Mo2Profile, warnings);
                var damaged = await HashArchivesAsync(archives, onProgress, ct);

                var iniFound = File.Exists(layout.ModOrganizerIni);
                var gamePath = iniFound ? ModOrganizerIni.GetGamePath(await File.ReadAllTextAsync(layout.ModOrganizerIni, ct)) : null;
                if (!iniFound)
                {
                    warnings.Add("ModOrganizer.ini isn't in the GAMMA folder, so Mod Organizer's game folder wasn't checked. Mod Organizer asks for it when it starts.");
                }

                return new GammaHealthReport(
                    enabled,
                    missing,
                    archives.Count,
                    notCached,
                    damaged,
                    iniFound,
                    gamePath,
                    ModOrganizerIni.ToWineZPath(p.Anomaly),
                    File.Exists(layout.Mo2Exe),
                    File.Exists(GetAnomalyExePath(p.Anomaly)),
                    warnings
                );
            },
            ct
        );

    public static string GetAnomalyExePath(string anomaly) => Path.Join(anomaly, "bin", AnomalyExe);

    /// <summary>
    /// Points Mod Organizer at the profile's Anomaly folder, leaving the rest of ModOrganizer.ini
    /// as it is.
    /// </summary>
    /// <exception cref="FileNotFoundException">ModOrganizer.ini is missing.</exception>
    public async Task FixGamePathAsync(CliProfile p, CancellationToken ct)
    {
        var ini = new GammaLayout(p.Gamma).ModOrganizerIni;
        var text = await File.ReadAllTextAsync(ini, ct);
        await AtomicFile.WriteAllTextAsync(ini, ModOrganizerIni.SetGamePath(text, ModOrganizerIni.ToWineZPath(p.Anomaly)), ct);
    }

    /// <summary>Deletes damaged archives so the next install downloads them again.</summary>
    public void DeleteArchives(IEnumerable<DamagedArchive> archives)
    {
        foreach (var archive in archives)
        {
            if (File.Exists(archive.Path))
            {
                File.Delete(archive.Path);
            }
        }
    }

    /// <summary>
    /// The same folder, whether its backslashes are doubled or not and whatever trailing ones
    /// either has. Drive letters ignore case; the rest is a Linux path, which doesn't.
    /// </summary>
    public static bool SameGamePath(string? stored, string expected)
    {
        if (stored is null)
        {
            return false;
        }
        var a = Normalize(stored);
        var b = Normalize(expected);
        return a.Length == b.Length
            && string.Equals(a[..Math.Min(2, a.Length)], b[..Math.Min(2, b.Length)], StringComparison.OrdinalIgnoreCase)
            && string.Equals(a[Math.Min(2, a.Length)..], b[Math.Min(2, b.Length)..], StringComparison.Ordinal);

        static string Normalize(string path) => path.Replace(@"\\", @"\").TrimEnd('\\');
    }

    /// <summary>
    /// A stored game folder as the player knows it: Z:\\home\\me\\anomaly is /home/me/anomaly.
    /// Other drives stay Windows paths, with the doubled backslashes made single.
    /// </summary>
    public static string ToDisplayPath(string stored)
    {
        var path = stored.Replace(@"\\", @"\");
        return path.StartsWith("Z:", StringComparison.OrdinalIgnoreCase)
            ? "/" + path[2..].Replace('\\', '/').Trim('/')
            : path;
    }

    /// <returns>How many mods the list enables, and the enabled ones with no folder.</returns>
    internal static async Task<(int Enabled, List<string> Missing)> CheckModFoldersAsync(GammaLayout layout, string mo2Profile, List<string> warnings)
    {
        var modListPath = layout.ModListPath(mo2Profile);
        if (!File.Exists(modListPath))
        {
            warnings.Add($"The {mo2Profile} profile has no mod list, so installed mods weren't checked.");
            return (0, []);
        }
        var enabled = (await ModListUtility.GetModListAsync(modListPath))
            .Where(m => m.Status == ModStatus.Enabled && !string.IsNullOrWhiteSpace(m.Name))
            // Separators are only headings in Mod Organizer's list, not mods with files.
            .Where(m => !m.Name.EndsWith(SeparatorSuffix, StringComparison.Ordinal))
            .Select(m => m.Name)
            .ToList();
        var missing = enabled.Where(name => !Directory.Exists(Path.Join(layout.ModsDir, name))).ToList();
        return (enabled.Count, missing);
    }

    /// <summary>
    /// The ModDB archives in the addon list the last install used that are in the cache, with
    /// the checksum ModDB lists. GitHub archives have no listed checksum to compare to.
    /// </summary>
    internal static (List<(string Path, string Name, string Md5)> Cached, int NotCached) GetCachedArchives(
        GammaLayout layout,
        string mo2Profile,
        List<string> warnings
    )
    {
        var listPath = Path.Join(layout.ProfileDir(mo2Profile), OfflineBackupService.ModPackMakerListFileName);
        if (!File.Exists(listPath))
        {
            warnings.Add($"The addon list from the last install isn't in the {mo2Profile} profile folder, so the download cache wasn't checked.");
            return ([], 0);
        }
        var listed = new ModPackMakerRecordFactory()
            .Create(File.ReadAllText(listPath))
            .Where(r => r.DlLink.Contains("moddb", StringComparison.Ordinal))
            .Where(r => !string.IsNullOrWhiteSpace(r.ZipName) && IsMd5(r.Md5ModDb))
            .DistinctBy(r => r.ZipName, StringComparer.Ordinal)
            .Select(r => (Path: Path.Join(layout.DownloadsDir, r.ZipName!.Trim()), Name: r.ZipName!.Trim(), Md5: r.Md5ModDb!.Trim().ToLowerInvariant()))
            .ToList();
        var cached = listed.Where(a => File.Exists(a.Path)).ToList();
        return (cached, listed.Count - cached.Count);
    }

    private static async Task<List<DamagedArchive>> HashArchivesAsync(
        List<(string Path, string Name, string Md5)> archives,
        Action<GammaHealthProgress>? onProgress,
        CancellationToken ct
    )
    {
        var sizes = archives.Select(a => new FileInfo(a.Path).Length).ToList();
        var bytesTotal = sizes.Sum();
        long bytesDone = 0;
        var archivesDone = 0;
        var damaged = new List<DamagedArchive>();
        var damagedLock = new Lock();
        onProgress?.Invoke(new GammaHealthProgress(0, archives.Count, 0, bytesTotal, null));

        // Archives are large and read whole; a few at a time keeps a hard drive from seeking
        // between them while still using the cores of an SSD.
        await Parallel.ForEachAsync(
            archives,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 4), CancellationToken = ct },
            async (archive, token) =>
            {
                string actual;
                try
                {
                    actual = await Md5Async(
                        archive.Path,
                        read =>
                        {
                            var done = Interlocked.Add(ref bytesDone, read);
                            onProgress?.Invoke(new GammaHealthProgress(Volatile.Read(ref archivesDone), archives.Count, done, bytesTotal, archive.Name));
                        },
                        token
                    );
                }
                catch (FileNotFoundException)
                {
                    // Removed while the check ran: it's downloaded again like any uncached archive.
                    return;
                }
                if (!string.Equals(actual, archive.Md5, StringComparison.OrdinalIgnoreCase))
                {
                    lock (damagedLock)
                    {
                        damaged.Add(new DamagedArchive(archive.Path, archive.Name, archive.Md5, actual));
                    }
                }
                var finished = Interlocked.Increment(ref archivesDone);
                onProgress?.Invoke(new GammaHealthProgress(finished, archives.Count, Interlocked.Read(ref bytesDone), bytesTotal, archive.Name));
            }
        );
        return damaged.OrderBy(d => d.Name, StringComparer.Ordinal).ToList();
    }

    private static async Task<string> Md5Async(string path, Action<int> onRead, CancellationToken ct)
    {
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.SequentialScan | FileOptions.Asynchronous);
        var buffer = new byte[1024 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            md5.AppendData(buffer, 0, read);
            onRead(read);
        }
        return Convert.ToHexStringLower(md5.GetHashAndReset());
    }

    private static bool IsMd5(string? s) => s?.Trim() is { Length: 32 } md5 && md5.All(char.IsAsciiHexDigit);
}
