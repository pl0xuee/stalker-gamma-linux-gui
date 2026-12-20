using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services.Steam;

/// <param name="Tag">The release name, e.g. "GE-Proton11-19".</param>
/// <param name="Name">
/// The build's own name, which is also its folder and Steam's internal name: the tarball's name
/// without ".tar.gz", e.g. "GE-Proton11-19-x86_64" (just the tag for older releases).
/// </param>
/// <param name="Size">Size of the .tar.gz in bytes.</param>
public sealed record GeProtonRelease(string Tag, string Name, string TarballUrl, string ChecksumUrl, long Size);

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

    private const string TarGz = ".tar.gz";

    public async Task<GeProtonRelease> GetLatestAsync(CancellationToken ct)
    {
        using var http = httpClientFactory.CreateClient(GuiHttp.ClientName);
        await using var stream = await http.GetStreamAsync(LatestReleaseUrl, ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return ParseRelease(doc.RootElement, RuntimeInformation.OSArchitecture);
    }

    /// <summary>
    /// The build for <paramref name="architecture"/> in a GitHub release, and its checksum.
    /// Releases since GE-Proton11 have one tarball per CPU ("GE-Proton11-19-x86_64.tar.gz");
    /// older ones a single unsuffixed tarball, which is x86_64.
    /// </summary>
    internal static GeProtonRelease ParseRelease(JsonElement root, Architecture architecture)
    {
        var tag = SafeName(root.GetProperty("tag_name").GetString() ?? "");
        var assets = root.GetProperty("assets")
            .EnumerateArray()
            .Select(a => new Asset(
                a.GetProperty("name").GetString() ?? "",
                a.GetProperty("browser_download_url").GetString(),
                a.TryGetProperty("size", out var size) ? size.GetInt64() : 0
            ))
            .ToList();
        var tarballs = assets.Where(a => a.Name.EndsWith(TarGz, StringComparison.OrdinalIgnoreCase)).ToList();
        var cpu = architecture switch
        {
            Architecture.X64 => "x86_64",
            Architecture.Arm64 => "aarch64",
            _ => null,
        };
        var tarball = cpu is null
            ? null
            : tarballs.FirstOrDefault(a => BuildName(a.Name).EndsWith("-" + cpu, StringComparison.OrdinalIgnoreCase));
        if (tarball is null && architecture == Architecture.X64 && tarballs.Count == 1 && !HasCpuSuffix(tarballs[0].Name))
        {
            tarball = tarballs[0];
        }
        if (tarball is not { Url: { } tarballUrl })
        {
            throw new InvalidDataException(
                $"{tag} has no build for this computer's processor ({RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()})."
            );
        }
        var name = BuildName(tarball.Name);
        var checksumName = name + ".sha512sum";
        if (assets.FirstOrDefault(a => a.Name.Equals(checksumName, StringComparison.OrdinalIgnoreCase))?.Url is not { } checksumUrl)
        {
            throw new InvalidDataException($"{tag} has no download with a checksum on GitHub. Try again later.");
        }
        return new GeProtonRelease(tag, SafeName(name), tarballUrl, checksumUrl, tarball.Size);
    }

    /// <summary>
    /// Installs <paramref name="release"/> into <paramref name="steamRoot"/>/compatibilitytools.d
    /// and returns it. A copy already there, under the build's name or the bare tag (as
    /// ProtonUp-Qt or a hand install may have put it), is used instead of downloading again.
    /// <paramref name="progress"/> gets the bytes downloaded so far.
    /// </summary>
    public async Task<CompatTool> InstallAsync(
        GeProtonRelease release,
        string steamRoot,
        IProgress<long>? progress,
        CancellationToken ct
    )
    {
        var toolsDir = Path.Join(steamRoot, "compatibilitytools.d");
        if (FindInstalled(toolsDir, release) is { } installed)
        {
            log.Append($"{release.Name} is already installed");
            return installed;
        }
        var target = Path.Join(toolsDir, release.Name);
        if (Path.Exists(target))
        {
            throw new InvalidOperationException(
                $"{HostCommands.Tilde(target)} is in the way, but it isn't a working Proton. Remove it, then try again."
            );
        }
        Directory.CreateDirectory(toolsDir);
        var needed = release.Size * SpaceFactor;
        if (disk.GetFreeBytes(toolsDir) is { } free && free < needed)
        {
            throw new InvalidOperationException(
                $"{release.Tag} needs about {DiskInfoService.FormatBytes(needed)} free next to Steam, and there's {DiskInfoService.FormatBytes(free)}. Free up space, then try again."
            );
        }

        var archive = Path.Join(toolsDir, $".{release.Name}{TarGz}.partial");
        var staging = Path.Join(toolsDir, $".{release.Name}.partial");
        try
        {
            using var http = httpClientFactory.CreateClient(GuiHttp.ClientName);
            var expected = ParseChecksum(await http.GetStringAsync(release.ChecksumUrl, ct));

            log.Append($"Downloading {release.Name} ({DiskInfoService.FormatBytes(release.Size)})");
            var actual = await DownloadAsync(http, release.TarballUrl, archive, progress, ct);
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"The {release.Tag} download was damaged (its checksum doesn't match). Try again."
                );
            }

            log.Append($"Unpacking {release.Name}");
            DeleteDirectory(staging);
            await using (var file = File.OpenRead(archive))
            {
                await Task.Run(() => ExtractTarGz(file, staging, ct), ct);
            }

            // The archive holds one folder, the build, with a compatibilitytool.vdf naming it.
            var top = Directory.GetDirectories(staging);
            if (top.Length != 1 || CompatToolCatalog.ReadCustomTool(top[0]) is null)
            {
                throw new InvalidDataException($"The {release.Tag} download doesn't look like a Proton build.");
            }
            Directory.Move(top[0], target);
            log.Append($"{release.Name} installed in {HostCommands.Tilde(toolsDir)}");
            return CompatToolCatalog.ReadCustomTool(target)
                ?? throw new InvalidDataException($"The {release.Tag} download doesn't look like a Proton build.");
        }
        finally
        {
            TryDelete(archive);
            DeleteDirectory(staging);
        }
    }

    /// <summary>
    /// A working copy of <paramref name="release"/> in <paramref name="toolsDir"/>: a folder
    /// named after the build or its tag, or any build whose internal name is one of those.
    /// </summary>
    internal static CompatTool? FindInstalled(string toolsDir, GeProtonRelease release)
    {
        bool Matches(string name) =>
            name.Equals(release.Name, StringComparison.OrdinalIgnoreCase)
            || name.Equals(release.Tag, StringComparison.OrdinalIgnoreCase);

        return CompatToolCatalog
            .SubDirectories(toolsDir)
            .Where(dir => !Path.GetFileName(dir).StartsWith('.'))
            .Select(CompatToolCatalog.ReadCustomTool)
            .OfType<CompatTool>()
            .FirstOrDefault(t => Matches(Path.GetFileName(t.Directory)) || Matches(t.InternalName));
    }

    /// <summary>
    /// Unpacks a .tar.gz into <paramref name="destination"/>. Refuses entries whose path would
    /// land outside it, and links that point outside it, followed through the archive's other
    /// links the way the system would follow them. Links are made last, so nothing is ever
    /// written or read through one; hard links become copies.
    /// </summary>
    internal static void ExtractTarGz(Stream gz, string destination, CancellationToken ct = default)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        Directory.CreateDirectory(root);
        var links = new Dictionary<string, (string Target, string EntryName)>(StringComparer.Ordinal);
        using (var gzip = new GZipStream(gz, CompressionMode.Decompress, leaveOpen: true))
        using (var reader = new TarReader(gzip))
        {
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
                        NotALink(path, entry.Name);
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
                        links[path] = (entry.LinkName, entry.Name);
                        break;
                    case TarEntryType.HardLink:
                        var source = Inside(root, Path.GetFullPath(Path.Join(root, entry.LinkName)), entry.Name);
                        if (links.ContainsKey(source))
                        {
                            throw new InvalidDataException($"The archive has a hard link to a symbolic link: {entry.Name}");
                        }
                        NoLinkedParents(root, source, entry.Name);
                        NotALink(source, entry.Name);
                        NotALink(path, entry.Name);
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        File.Copy(source, path, overwrite: true);
                        break;
                    default:
                        // Device files, FIFOs and the like have no place in a Proton build.
                        break;
                }
            }
        }

        foreach (var (path, (target, entryName)) in links)
        {
            ct.ThrowIfCancellationRequested();
            FollowsInside(root, path, target, links, entryName);
            NoLinkedParents(root, path, entryName);
            if (Path.Exists(path) || new FileInfo(path).LinkTarget is not null)
            {
                throw new InvalidDataException($"The archive writes through a link: {entryName}");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.CreateSymbolicLink(path, target);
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
    /// Follows a link at <paramref name="path"/> to <paramref name="target"/> component by
    /// component, through the archive's own links as the system would, and refuses it if any
    /// step leaves <paramref name="root"/>. A link to "d", where "d" links to "..", reads as
    /// inside on its own but isn't.
    /// </summary>
    private static void FollowsInside(
        string root,
        string path,
        string target,
        Dictionary<string, (string Target, string EntryName)> links,
        string entryName
    )
    {
        var current = Path.GetDirectoryName(path)!;
        var parts = new Stack<string>(Components(target));
        var hops = 0;
        while (parts.TryPop(out var part))
        {
            if (part == "..")
            {
                current = Path.GetDirectoryName(current) ?? "";
                if (current != root && !current.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"The archive has a link outside its folder: {entryName}");
                }
            }
            else if (links.TryGetValue(Path.Join(current, part), out var next))
            {
                if (++hops > MaxLinkHops || Path.IsPathRooted(next.Target))
                {
                    throw new InvalidDataException($"The archive has a link outside its folder: {entryName}");
                }
                foreach (var nextPart in Components(next.Target))
                {
                    parts.Push(nextPart);
                }
            }
            else
            {
                current = Path.Join(current, part);
            }
        }

        static IEnumerable<string> Components(string link) =>
            link.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").Reverse();
    }

    private static void NotALink(string path, string entryName)
    {
        if (new FileInfo(path).LinkTarget is not null)
        {
            throw new InvalidDataException($"The archive writes through a link: {entryName}");
        }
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

    private sealed record Asset(string Name, string? Url, long Size);

    /// <summary>The asset name without ".tar.gz".</summary>
    private static string BuildName(string tarball) => tarball[..^TarGz.Length];

    private static bool HasCpuSuffix(string tarball) =>
        BuildName(tarball) is var name
        && (name.EndsWith("-x86_64", StringComparison.OrdinalIgnoreCase) || name.EndsWith("-aarch64", StringComparison.OrdinalIgnoreCase));

    /// <summary>Linux gives up after 40 links in one path (ELOOP).</summary>
    private const int MaxLinkHops = 40;

    /// <summary>A release name is used as a folder name; anything but a plain name is refused.</summary>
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
