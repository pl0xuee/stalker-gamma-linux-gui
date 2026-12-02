using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Stalker.Gamma.GammaInstallerServices;
using Stalker.Gamma.Utilities;

namespace StalkerGamma.Gui.Services;

public sealed record AnomalyCheckResult(int Ok, List<string> Corrupt, List<string> Missing);

/// <summary>
/// Ported from stalker-gamma-cli/Commands/Anomaly.cs: verify an Anomaly install against
/// tools/checksums.md5, purge shader cache, delete ReShade leftovers.
/// </summary>
public class AnomalyService
{
    public async Task<AnomalyCheckResult> CheckAsync(
        string anomaly,
        Action<double>? onProgress = null,
        CancellationToken cancellationToken = default
    )
    {
        if (!Directory.Exists(anomaly))
        {
            throw new DirectoryNotFoundException($"Directory {anomaly} doesn't exist");
        }
        var checksumsPath = Path.Join(anomaly, "tools", "checksums.md5");
        if (!File.Exists(checksumsPath))
        {
            throw new FileNotFoundException($"File {checksumsPath} doesn't exist");
        }

        var checksums = (await File.ReadAllTextAsync(checksumsPath, cancellationToken))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line =>
                line.Split(
                    ' ',
                    2,
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                )
            )
            // A truncated or hand-edited checksums.md5 must not blow up the whole check.
            .Where(split => split.Length == 2)
            .Select(split =>
            {
                return (
                    Md5: split[0],
                    Path: Path.GetFullPath(
                        split[1]
                            .Replace("*", $"{anomaly}{Path.DirectorySeparatorChar}")
                            .Replace('\\', Path.DirectorySeparatorChar)
                    )
                );
            })
            .ToList();

        var ok = 0;
        var corrupt = new List<string>();
        var missing = new List<string>();
        var done = 0;
        foreach (var (md5, path) in checksums)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(path))
            {
                missing.Add(path);
            }
            else
            {
                var actual = await HashUtils.HashFile(
                    path,
                    HashAlgorithmName.MD5,
                    cancellationToken: cancellationToken
                );
                if (string.Equals(actual, md5, StringComparison.OrdinalIgnoreCase))
                {
                    ok++;
                }
                else
                {
                    corrupt.Add(path);
                }
            }
            onProgress?.Invoke((double)++done / checksums.Count);
        }
        return new AnomalyCheckResult(ok, corrupt, missing);
    }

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
}
