using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Services.Maintenance;

/// <summary>
/// Registered so pages can depend on <see cref="IBackupService"/> now; the maintenance
/// package replaces this class with the real implementation.
/// </summary>
public sealed class BackupService : IBackupService
{
    private const string NotAvailable = "Backups aren't available in this version.";

    public Task<BackupInfo> CreateAsync(CliProfile p, string reason, IProgress<double>? progress, CancellationToken ct) =>
        throw new NotSupportedException(NotAvailable);

    public Task<IReadOnlyList<BackupInfo>> ListAsync(CliProfile p, CancellationToken ct) =>
        throw new NotSupportedException(NotAvailable);

    public Task RestoreAsync(CliProfile p, BackupInfo b, CancellationToken ct) =>
        throw new NotSupportedException(NotAvailable);

    public string GetBackupFolder(CliProfile p) => throw new NotSupportedException(NotAvailable);
}
