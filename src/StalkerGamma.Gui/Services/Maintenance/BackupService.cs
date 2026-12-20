using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services.Maintenance;

/// <summary>What a backup zip says about itself, stored in it as manifest.json.</summary>
/// <param name="Gamma">The GAMMA folder it was made from, so backups of other installs sharing the folder aren't listed.</param>
/// <param name="Files">Every file in the backup, by its name in the zip.</param>
public sealed record BackupManifest(
    int Version,
    DateTimeOffset Created,
    string Reason,
    string? GammaCommit,
    string Profile,
    string Gamma,
    string Anomaly,
    int SaveCount,
    IReadOnlyList<string> Files
);

[JsonSerializable(typeof(BackupManifest))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class BackupManifestCtx : JsonSerializerContext;

/// <summary>
/// Zips the player's data (saves, game settings, MCM settings and the mod list) so it can be put
/// back after an update or a reinstall goes wrong. Backups go in one folder, newest
/// <see cref="GuiSettings.BackupKeep"/> kept.
/// </summary>
public sealed class BackupService : IBackupService
{
    public const string ManualReason = "Manual";
    public const string BeforeUpdateReason = "Before update";
    public const string BeforeRestoreReason = "Before restore";

    internal const string ManifestName = "manifest.json";
    private const string AnomalyRoot = "anomaly/";
    private const string GammaRoot = "gamma/";
    private const string PartialExtension = ".partial";
    private const int ManifestVersion = 1;

    public BackupService(GuiSettingsService settings, InstallStateService installState)
        : this(
            () => settings.Current.BackupFolder,
            () => settings.Current.BackupKeep,
            p => installState.Get(p).GammaCommitShort,
            TimeProvider.System
        ) { }

    internal BackupService(
        Func<string?> backupFolder,
        Func<int> keep,
        Func<CliProfile, string?> gammaCommit,
        TimeProvider time
    )
    {
        _backupFolder = backupFolder;
        _keep = keep;
        _gammaCommit = gammaCommit;
        _time = time;
    }

    public string GetBackupFolder(CliProfile p) =>
        _backupFolder() is { } folder && !string.IsNullOrWhiteSpace(folder)
            ? Path.GetFullPath(folder)
            : Path.Join(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(p.Gamma))), "backups");

    /// <summary>
    /// Writes a new backup, then deletes the oldest past <see cref="GuiSettings.BackupKeep"/>.
    /// It's written with a .partial extension first, so a failed or cancelled backup never looks
    /// finished.
    /// </summary>
    /// <param name="progress">Fraction of the bytes written, 0 to 1.</param>
    public Task<BackupInfo> CreateAsync(CliProfile p, string reason, IProgress<double>? progress, CancellationToken ct) =>
        Task.Run(() => Create(p, reason, progress, keepAlso: null, ct), ct);

    /// <summary>Backups of <paramref name="p"/>'s GAMMA folder, newest first.</summary>
    public Task<IReadOnlyList<BackupInfo>> ListAsync(CliProfile p, CancellationToken ct) =>
        Task.Run<IReadOnlyList<BackupInfo>>(() => List(p, ct), ct);

    /// <summary>
    /// Backs up the current data first, then writes every file in <paramref name="b"/> back to
    /// where it came from. Files made since the backup are left alone.
    /// </summary>
    /// <exception cref="InvalidDataException">The zip isn't a backup made by this app, or has a file that would land outside the GAMMA or Anomaly folder.</exception>
    public Task RestoreAsync(CliProfile p, BackupInfo b, CancellationToken ct) =>
        Task.Run(
            () =>
            {
                using (var check = ZipFile.OpenRead(b.Path))
                {
                    // Before anything is written, including the backup of the current data.
                    Plan(check, p);
                }
                Create(p, BeforeRestoreReason, progress: null, keepAlso: b.Path, ct);
                Restore(p, b.Path, ct);
            },
            ct
        );

    private BackupInfo Create(CliProfile p, string reason, IProgress<double>? progress, string? keepAlso, CancellationToken ct)
    {
        var files = GetFilesToBackUp(p);
        var folder = GetBackupFolder(p);
        Directory.CreateDirectory(folder);
        var now = _time.GetUtcNow();
        var commit = _gammaCommit(p);
        var path = GetFreeName(folder, now.ToLocalTime(), commit);
        var partial = path + PartialExtension;
        var total = Math.Max(1, files.Sum(f => f.Length));
        long written = 0;
        var saveCount = CountSaves(files.Select(f => f.EntryName));

        try
        {
            using (var stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1024 * 1024))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var file in files)
                {
                    ct.ThrowIfCancellationRequested();
                    var entry = zip.CreateEntry(file.EntryName, CompressionLevel.Fastest);
                    entry.LastWriteTime = File.GetLastWriteTime(file.FullPath);
                    using var source = new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var target = entry.Open();
                    var buffer = new byte[81920];
                    int read;
                    while ((read = source.Read(buffer)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        target.Write(buffer.AsSpan(0, read));
                        written += read;
                        progress?.Report((double)written / total);
                    }
                }

                var manifest = new BackupManifest(
                    ManifestVersion,
                    now,
                    reason,
                    commit,
                    p.ProfileName,
                    FullPath(p.Gamma),
                    FullPath(p.Anomaly),
                    saveCount,
                    files.Select(f => f.EntryName).ToList()
                );
                using var manifestStream = zip.CreateEntry(ManifestName, CompressionLevel.Fastest).Open();
                JsonSerializer.Serialize(manifestStream, manifest, BackupManifestCtx.Default.BackupManifest);
            }
            File.Move(partial, path);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
        progress?.Report(1);

        Rotate(p, keep: path, keepAlso, ct);
        return new BackupInfo(path, now, new FileInfo(path).Length, reason, commit, saveCount);
    }

    /// <summary>Deletes this install's oldest backups past the number to keep.</summary>
    private void Rotate(CliProfile p, string keep, string? keepAlso, CancellationToken ct)
    {
        var toDelete = List(p, ct)
            .Skip(Math.Max(1, _keep()))
            .Where(b => b.Path != keep && b.Path != keepAlso);
        foreach (var old in toDelete)
        {
            TryDelete(old.Path);
        }
    }

    private List<BackupInfo> List(CliProfile p, CancellationToken ct)
    {
        var folder = GetBackupFolder(p);
        if (!Directory.Exists(folder))
        {
            return [];
        }
        var gamma = FullPath(p.Gamma);
        var backups = new List<BackupInfo>();
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.zip"))
        {
            ct.ThrowIfCancellationRequested();
            if (ReadManifest(file.FullName) is { } m && m.Gamma == gamma)
            {
                backups.Add(new BackupInfo(file.FullName, m.Created, file.Length, m.Reason, m.GammaCommit, m.SaveCount));
            }
        }
        return backups.OrderByDescending(b => b.CreatedUtc).ThenByDescending(b => b.Path, StringComparer.Ordinal).ToList();
    }

    /// <returns>The manifest, or null when the zip isn't a backup made by this app.</returns>
    internal static BackupManifest? ReadManifest(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            if (zip.GetEntry(ManifestName) is not { } entry)
            {
                return null;
            }
            using var stream = entry.Open();
            return JsonSerializer.Deserialize(stream, BackupManifestCtx.Default.BackupManifest);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void Restore(CliProfile p, string zipPath, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var (entry, target) in Plan(zip, p))
        {
            ct.ThrowIfCancellationRequested();
            var dir = Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(dir);
            var tmp = Path.Join(dir, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
            try
            {
                using (var source = entry.Open())
                using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    source.CopyTo(stream);
                    stream.Flush(flushToDisk: true);
                }
                File.SetLastWriteTime(tmp, entry.LastWriteTime.LocalDateTime);
                File.Move(tmp, target, overwrite: true);
            }
            catch
            {
                TryDelete(tmp);
                throw;
            }
        }
    }

    /// <summary>Where each file in the backup goes.</summary>
    /// <exception cref="InvalidDataException">The zip isn't a backup or a file would land outside its folder.</exception>
    internal static List<(ZipArchiveEntry Entry, string Target)> Plan(ZipArchive zip, CliProfile p)
    {
        if (zip.GetEntry(ManifestName) is null)
        {
            throw new InvalidDataException("This file isn't a backup made by this app, so nothing was restored.");
        }
        var anomaly = FullPath(p.Anomaly);
        var gamma = FullPath(p.Gamma);
        var plan = new List<(ZipArchiveEntry, string)>();
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName == ManifestName || entry.FullName.EndsWith('/'))
            {
                continue;
            }
            var name = entry.FullName.Replace('\\', '/');
            var (root, relative) =
                name.StartsWith(AnomalyRoot, StringComparison.Ordinal) ? (anomaly, name[AnomalyRoot.Length..])
                : name.StartsWith(GammaRoot, StringComparison.Ordinal) ? (gamma, name[GammaRoot.Length..])
                : (null, name);
            var target = root is null ? null : Path.GetFullPath(Path.Join(root, relative));
            if (root is null || target is null || !target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"The backup has a file that would be written outside the GAMMA and Anomaly folders ({entry.FullName}), so nothing was restored."
                );
            }
            plan.Add((entry, target));
        }
        return plan;
    }

    /// <summary>The files a backup has, with their name in the zip.</summary>
    internal static List<BackupFile> GetFilesToBackUp(CliProfile p)
    {
        var anomaly = FullPath(p.Anomaly);
        var gamma = FullPath(p.Gamma);
        var files = new List<BackupFile>();
        AddFolder(anomaly, Path.Join("appdata", "savedgames"), AnomalyRoot);
        AddFolder(gamma, Path.Join("overwrite", "appdata", "savedgames"), GammaRoot);
        AddFile(anomaly, Path.Join("appdata", "user.ltx"), AnomalyRoot);
        AddFile(gamma, Path.Join("overwrite", "gamedata", "configs", "axr_options.ltx"), GammaRoot);
        AddFile(gamma, Path.GetRelativePath(gamma, new GammaLayout(gamma).ModListPath(p.Mo2Profile)), GammaRoot);
        return files;

        void AddFolder(string root, string relative, string prefix)
        {
            var dir = Path.Join(root, relative);
            if (!Directory.Exists(dir))
            {
                return;
            }
            var found = new DirectoryInfo(dir)
                .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
                .Where(f => f.LinkTarget is null)
                .Select(f => new BackupFile(f.FullName, prefix + Path.GetRelativePath(root, f.FullName).Replace('\\', '/'), f.Length))
                .OrderBy(f => f.EntryName, StringComparer.Ordinal);
            files.AddRange(found);
        }

        void AddFile(string root, string relative, string prefix)
        {
            var file = new FileInfo(Path.Join(root, relative));
            if (file.Exists)
            {
                files.Add(new BackupFile(file.FullName, prefix + relative.Replace('\\', '/'), file.Length));
            }
        }
    }

    /// <summary>A save is a .scop file and a .scoc file with the same name.</summary>
    internal static int CountSaves(IEnumerable<string> entryNames) =>
        entryNames
            .Where(n => n.Contains("/savedgames/", StringComparison.Ordinal))
            .Where(n => n.EndsWith(".scop", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".scoc", StringComparison.OrdinalIgnoreCase))
            .Select(n => Path.GetFileNameWithoutExtension(n).ToLowerInvariant())
            .Distinct()
            .Count();

    /// <summary>GAMMA-2026-12-19_1430-1a2b3c4.zip, with -2, -3… when one was already made that minute.</summary>
    internal static string GetFreeName(string folder, DateTimeOffset localTime, string? commit)
    {
        var stem = $"GAMMA-{localTime:yyyy-MM-dd_HHmm}" + (string.IsNullOrEmpty(commit) ? "" : $"-{commit}");
        var path = Path.Join(folder, $"{stem}.zip");
        for (var n = 2; File.Exists(path) || File.Exists(path + PartialExtension); n++)
        {
            path = Path.Join(folder, $"{stem}-{n}.zip");
        }
        return path;
    }

    private static string FullPath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Best effort: a leftover file is never listed, since only zips with a manifest are backups.
        }
    }

    private readonly Func<string?> _backupFolder;
    private readonly Func<int> _keep;
    private readonly Func<CliProfile, string?> _gammaCommit;
    private readonly TimeProvider _time;
}

/// <param name="EntryName">Its name in the zip, under anomaly/ or gamma/.</param>
internal sealed record BackupFile(string FullPath, string EntryName, long Length);
