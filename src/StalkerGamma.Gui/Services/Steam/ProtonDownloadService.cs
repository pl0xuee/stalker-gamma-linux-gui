using System;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services.Steam;

/// <param name="Tag">The release name, which is also its folder and Steam's internal name, e.g. "GE-Proton10-4".</param>
/// <param name="Size">Size of the .tar.gz in bytes.</param>
public sealed record GeProtonRelease(string Tag, string TarballUrl, string ChecksumUrl, long Size);

/// <summary>
/// Downloads the latest GE-Proton from GitHub into Steam's compatibilitytools.d. The archive's
/// SHA-512 is checked against the published one, and it's unpacked into a hidden folder that
/// only gets its real name once complete, so Steam never sees half a Proton.
/// </summary>
public class ProtonDownloadService(IHttpClientFactory httpClientFactory, DiskInfoService disk, LogService log)
{
    public const string LatestReleaseUrl = "https://api.github.com/repos/GloriousEggroll/proton-ge-custom/releases/latest";

    /// <summary>Unpacked, a release takes about three times its download size; with the archive itself, four.</summary>
    private const int SpaceFactor = 4;

    public async Task<GeProtonRelease> GetLatestAsync(CancellationToken ct)
    {
        using var http = httpClientFactory.CreateClient(GuiHttp.ClientName);
        await using var stream = await http.GetStreamAsync(LatestReleaseUrl, ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? throw new InvalidDataException("The GE-Proton release has no name.");
        string? tarball = null;
        string? checksum = null;
        long size = 0;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            var url = asset.GetProperty("browser_download_url").GetString();
            if (name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
            {
                tarball = url;
                size = asset.GetProperty("size").GetInt64();
            }
            else if (name.EndsWith(".sha512sum", StringComparison.OrdinalIgnoreCase))
            {
                checksum = url;
            }
        }
        if (tarball is null || checksum is null)
        {
            throw new InvalidDataException($"{tag} has no download with a checksum on GitHub. Try again later.");
        }
        return new GeProtonRelease(SafeName(tag), tarball, checksum, size);
    }

    /// <summary>
    /// Installs <paramref name="release"/> into <paramref name="steamRoot"/>/compatibilitytools.d
    /// and returns its folder. <paramref name="progress"/> gets the bytes downloaded so far.
    /// </summary>
    public async Task<string> InstallAsync(
        GeProtonRelease release,
        string steamRoot,
        IProgress<long>? progress,
        CancellationToken ct
    )
    {
        var toolsDir = Path.Join(steamRoot, "compatibilitytools.d");
        var target = Path.Join(toolsDir, release.Tag);
        if (File.Exists(Path.Join(target, "proton")))
        {
            log.Append($"{release.Tag} is already installed");
            return target;
        }
        Directory.CreateDirectory(toolsDir);
        var needed = release.Size * SpaceFactor;
        if (disk.GetFreeBytes(toolsDir) is { } free && free < needed)
        {
            throw new InvalidOperationException(
                $"{release.Tag} needs about {DiskInfoService.FormatBytes(needed)} free next to Steam, and there's {DiskInfoService.FormatBytes(free)}. Free up space, then try again."
            );
        }

        var archive = Path.Join(toolsDir, $".{release.Tag}.tar.gz.partial");
        var staging = Path.Join(toolsDir, $".{release.Tag}.partial");
        try
        {
            using var http = httpClientFactory.CreateClient(GuiHttp.ClientName);
            var expected = ParseChecksum(await http.GetStringAsync(release.ChecksumUrl, ct));

            log.Append($"Downloading {release.Tag} ({DiskInfoService.FormatBytes(release.Size)})");
            var actual = await DownloadAsync(http, release.TarballUrl, archive, progress, ct);
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"The {release.Tag} download was damaged (its checksum doesn't match). Try again."
                );
            }

            log.Append($"Unpacking {release.Tag}");
            DeleteDirectory(staging);
            await using (var file = File.OpenRead(archive))
            {
                await Task.Run(() => ExtractTarGz(file, staging, ct), ct);
            }

            // The archive holds one folder named after the release.
            var top = Directory.GetDirectories(staging);
            if (top.Length != 1 || !File.Exists(Path.Join(top[0], "proton")))
            {
                throw new InvalidDataException($"The {release.Tag} download doesn't look like a Proton build.");
            }
            Directory.Move(top[0], target);
            log.Append($"{release.Tag} installed in {HostCommands.Tilde(toolsDir)}");
            return target;
        }
        finally
        {
            TryDelete(archive);
            DeleteDirectory(staging);
        }
    }

    /// <summary>
    /// Unpacks a .tar.gz into <paramref name="destination"/>. Refuses entries whose path, or
    /// whose link target, would land outside it; hard links become copies.
    /// </summary>
    internal static void ExtractTarGz(Stream gz, string destination, CancellationToken ct = default)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        Directory.CreateDirectory(root);
        using var gzip = new GZipStream(gz, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new TarReader(gzip);
        while (reader.GetNextEntry() is { } entry)
        {
            ct.ThrowIfCancellationRequested();
            var path = Inside(root, Path.GetFullPath(Path.Join(root, entry.Name)), entry.Name);
            NoLinkedParents(root, path, entry.Name);
            switch (entry.EntryType)
            {
                case TarEntryType.Directory:
                    Directory.CreateDirectory(path);
                    break;
                case TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile:
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using (var output = File.Create(path))
                    {
                        entry.DataStream?.CopyTo(output);
                    }
                    if (!OperatingSystem.IsWindows())
                    {
                        File.SetUnixFileMode(path, entry.Mode & FileModeMask);
                    }
                    break;
                case TarEntryType.SymbolicLink:
                    if (Path.IsPathRooted(entry.LinkName))
                    {
                        throw new InvalidDataException($"The archive has a link outside its folder: {entry.Name}");
                    }
                    Inside(root, Path.GetFullPath(entry.LinkName, Path.GetDirectoryName(path)!), entry.Name);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.CreateSymbolicLink(path, entry.LinkName);
                    break;
                case TarEntryType.HardLink:
                    var source = Inside(root, Path.GetFullPath(Path.Join(root, entry.LinkName)), entry.Name);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.Copy(source, path, overwrite: true);
                    break;
                default:
                    // Device files, FIFOs and the like have no place in a Proton build.
                    break;
            }
        }
    }

    /// <summary>The hex digest from a "sha512sum" file: "&lt;hex&gt;  GE-Proton10-4.tar.gz".</summary>
    internal static string ParseChecksum(string text)
    {
        var hex = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (hex.Length != 128 || !hex.All(Uri.IsHexDigit))
        {
            throw new InvalidDataException("GitHub returned an unreadable checksum for GE-Proton. Try again later.");
        }
        return hex;
    }

    private static async Task<string> DownloadAsync(
        HttpClient http,
        string url,
        string path,
        IProgress<long>? progress,
        CancellationToken ct
    )
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = File.Create(path);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
        var buffer = new byte[1 << 16];
        long done = 0;
        var lastReport = Environment.TickCount64;
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            sha.AppendData(buffer, 0, read);
            done += read;
            if (Environment.TickCount64 - lastReport >= 200)
            {
                lastReport = Environment.TickCount64;
                progress?.Report(done);
            }
        }
        progress?.Report(done);
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private static string Inside(string root, string fullPath, string entryName)
    {
        if (!fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"The archive has a file outside its folder: {entryName}");
        }
        return fullPath;
    }

    /// <summary>
    /// Refuses to write through a folder that is a link: a link to "." passes the path check
    /// above, yet "link/../../x" written through it would land outside.
    /// </summary>
    private static void NoLinkedParents(string root, string path, string entryName)
    {
        for (var dir = Path.GetDirectoryName(path); dir is not null && dir.Length > root.Length; dir = Path.GetDirectoryName(dir))
        {
            if (new DirectoryInfo(dir).LinkTarget is not null)
            {
                throw new InvalidDataException($"The archive writes through a link: {entryName}");
            }
        }
    }

    /// <summary>A tag is used as a folder name; anything but a plain name is refused.</summary>
    private static string SafeName(string tag) =>
        tag.Length > 0 && tag.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') && !tag.StartsWith('.')
            ? tag
            : throw new InvalidDataException($"Unexpected GE-Proton release name: {tag}");

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void DeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private const UnixFileMode FileModeMask = (UnixFileMode)0b111_111_111;
}
