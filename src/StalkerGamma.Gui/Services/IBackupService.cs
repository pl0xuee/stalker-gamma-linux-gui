using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Services;

/// <summary>A backup of a profile's player data (saves, settings, MO2 profiles).</summary>
/// <param name="Path">The backup archive.</param>
/// <param name="Reason">Why it was made, e.g. "Before update".</param>
/// <param name="GammaCommit">GAMMA version installed when it was made, if known.</param>
/// <param name="SaveCount">Number of game saves in it.</param>
public sealed record BackupInfo(
    string Path,
    DateTimeOffset CreatedUtc,
    long SizeBytes,
    string Reason,
    string? GammaCommit,
    int SaveCount
);

/// <summary>Backs up and restores a profile's player data.</summary>
public interface IBackupService
{
    Task<BackupInfo> CreateAsync(CliProfile p, string reason, IProgress<double>? progress, CancellationToken ct);

    /// <summary>Backups of <paramref name="p"/>, newest first.</summary>
    Task<IReadOnlyList<BackupInfo>> ListAsync(CliProfile p, CancellationToken ct);

    Task RestoreAsync(CliProfile p, BackupInfo b, CancellationToken ct);

    /// <summary>Where backups of <paramref name="p"/> are kept.</summary>
    string GetBackupFolder(CliProfile p);
}
