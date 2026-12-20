using System;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services;

public sealed record AppUpdateCheck(
    bool UpdateAvailable,
    string CurrentVersion,
    string LatestTag,
    string ReleaseUrl,
    string? AssetUrl,
    string? AssetSha256
);

/// <summary>Checks this app's own GitHub Releases for a newer version and self-updates.</summary>
public class AppUpdateService(IHttpClientFactory hcf)
{
    public const string RepoOwner = "pl0xuee";
    public const string RepoName = "stalker-gamma-linux-gui";

    /// <summary>The version this build was stamped with, e.g. "0.3.0" or "0.3.0-rc1".</summary>
    public static string CurrentVersion { get; } = ReadCurrentVersion();

    private static string ReadCurrentVersion()
    {
        var assembly = Assembly.GetExecutingAssembly();
        // The informational version keeps a pre-release suffix; the build adds "+<commit>".
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0];
        if (!string.IsNullOrWhiteSpace(informational))
        {
            return informational;
        }
        return assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";
    }

    /// <summary>The AppImage file we were launched from; null when not running as an AppImage.</summary>
    public static string? InstalledAppImagePath => Environment.GetEnvironmentVariable("APPIMAGE");

    public async Task<AppUpdateCheck> CheckAsync(CancellationToken ct = default)
    {
        var json = await _httpClient.GetStringAsync(
            $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest",
            ct
        );
        using var doc = JsonDocument.Parse(json);
        var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
        var url = doc.RootElement.GetProperty("html_url").GetString() ?? "";
        string? assetUrl = null;
        string? assetSha256 = null;
        if (doc.RootElement.TryGetProperty("assets", out var assets))
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (name.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase))
                {
                    assetUrl = asset.GetProperty("browser_download_url").GetString();
                    // GitHub exposes a per-asset content digest ("sha256:<hex>"); use it to
                    // verify the download before executing it.
                    if (asset.TryGetProperty("digest", out var digest)
                        && digest.GetString() is { } d
                        && d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    {
                        assetSha256 = d["sha256:".Length..];
                    }
                    break;
                }
            }
        }
        return new AppUpdateCheck(IsNewer(tag, CurrentVersion), CurrentVersion, tag, url, assetUrl, assetSha256);
    }

    /// <summary>
    /// Whether release <paramref name="tag"/> ("v0.3.0", "0.3.0-rc2") is newer than
    /// <paramref name="current"/>, by semantic versioning: a pre-release comes before its release,
    /// and "rc10" after "rc9". False when either can't be read as a version.
    /// </summary>
    internal static bool IsNewer(string tag, string current) =>
        TryParse(tag, out var latest)
        && TryParse(current, out var running)
        && Compare(latest, running) > 0;

    private static bool TryParse(string text, out (Version Core, string[] Pre) version)
    {
        version = default;
        var trimmed = text.Trim().TrimStart('v', 'V').Split('+')[0];
        var dash = trimmed.IndexOf('-');
        var core = dash < 0 ? trimmed : trimmed[..dash];
        var pre = dash < 0 ? "" : trimmed[(dash + 1)..];
        if (!Version.TryParse(core, out var parsed) || (dash >= 0 && pre.Length == 0))
        {
            return false;
        }
        // 0.3 and 0.3.0 are the same release.
        parsed = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0));
        version = (parsed, pre.Length == 0 ? [] : pre.Split('.'));
        return true;
    }

    private static int Compare((Version Core, string[] Pre) a, (Version Core, string[] Pre) b)
    {
        var core = a.Core.CompareTo(b.Core);
        if (core != 0)
        {
            return core;
        }
        // A release is newer than any of its pre-releases.
        if (a.Pre.Length == 0 || b.Pre.Length == 0)
        {
            return a.Pre.Length == b.Pre.Length ? 0
                : a.Pre.Length == 0 ? 1
                : -1;
        }
        for (var i = 0; i < Math.Min(a.Pre.Length, b.Pre.Length); i++)
        {
            var part = ComparePart(a.Pre[i], b.Pre[i]);
            if (part != 0)
            {
                return part;
            }
        }
        return a.Pre.Length.CompareTo(b.Pre.Length);
    }

    /// <summary>Numbers compare as numbers, and so do trailing numbers after the same word.</summary>
    private static int ComparePart(string a, string b)
    {
        var (aWord, aNumber) = SplitTrailingNumber(a);
        var (bWord, bNumber) = SplitTrailingNumber(b);
        var word = string.CompareOrdinal(aWord, bWord);
        if (word != 0)
        {
            return word;
        }
        return (aNumber ?? -1).CompareTo(bNumber ?? -1);
    }

    private static (string Word, long? Number) SplitTrailingNumber(string part)
    {
        var start = part.Length;
        while (start > 0 && char.IsAsciiDigit(part[start - 1]))
        {
            start--;
        }
        return start < part.Length && long.TryParse(part[start..], out var n)
            ? (part[..start], n)
            : (part, null);
    }

    /// <summary>
    /// Downloads the release AppImage next to the installed one and atomically swaps it in.
    /// The running instance keeps its mounted (old) image; caller relaunches and exits.
    /// Returns the path to the updated AppImage.
    /// </summary>
    public async Task<string> DownloadAndInstallAsync(
        string assetUrl,
        string? expectedSha256,
        IProgress<double>? progress = null,
        CancellationToken ct = default
    )
    {
        var target =
            InstalledAppImagePath
            ?? throw new InvalidOperationException("Not running from an AppImage");
        // Same directory as the target so the final rename is atomic (same filesystem).
        var staging = target + ".update-new";
        try
        {
            byte[] hash;
            using (var response = await _httpClient.GetAsync(
                assetUrl,
                HttpCompletionOption.ResponseHeadersRead,
                ct
            ))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength;
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                await using var dest = File.Create(staging);
                using var sha = System.Security.Cryptography.SHA256.Create();
                var buffer = new byte[1 << 16];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    await dest.WriteAsync(buffer.AsMemory(0, read), ct);
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    done += read;
                    if (total > 0)
                    {
                        progress?.Report((double)done / total.Value);
                    }
                }
                sha.TransformFinalBlock([], 0, 0);
                hash = sha.Hash!;
            }

            // Never execute an unverified binary. GitHub always supplies the digest; if it's
            // ever absent, refuse rather than swap in something we can't check.
            var actual = Convert.ToHexStringLower(hash);
            if (string.IsNullOrEmpty(expectedSha256))
            {
                throw new InvalidOperationException(
                    "Release asset has no published checksum; refusing to install unverified update"
                );
            }
            if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Downloaded update failed checksum verification (expected {expectedSha256}, got {actual})"
                );
            }
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(
                    staging,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                        | UnixFileMode.OtherRead | UnixFileMode.OtherExecute
                );
            }
            File.Move(staging, target, overwrite: true);
            return target;
        }
        catch
        {
            try
            {
                File.Delete(staging);
            }
            catch
            {
                // best-effort cleanup of the partial download
            }
            throw;
        }
    }

    private readonly HttpClient _httpClient = hcf.CreateClient(GuiHttp.ClientName);
}
