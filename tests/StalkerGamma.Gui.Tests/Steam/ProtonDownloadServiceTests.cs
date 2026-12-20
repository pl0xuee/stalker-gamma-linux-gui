using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Steam;

public sealed class ProtonDownloadServiceTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static MemoryStream TarGz(params TarEntry[] entries)
    {
        var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (var entry in entries)
            {
                tar.WriteEntry(entry);
            }
        }
        output.Position = 0;
        return output;
    }

    private static PaxTarEntry Regular(string name, string contents, UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite) =>
        new(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(contents)), Mode = mode };

    private static PaxTarEntry Link(string name, string target) => new(TarEntryType.SymbolicLink, name) { LinkName = target };

    private string Destination => _dir.Join("out");

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ExtractTarGz_WritesFilesFoldersAndModes()
    {
        var executable = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        using var archive = TarGz(
            new PaxTarEntry(TarEntryType.Directory, "GE-Proton10-4/"),
            Regular("GE-Proton10-4/proton", "#!/bin/sh\n", executable),
            Regular("GE-Proton10-4/files/lib/wine.so", "elf"),
            Link("GE-Proton10-4/files/lib64", "lib")
        );

        ProtonDownloadService.ExtractTarGz(archive, Destination, TestContext.Current.CancellationToken);

        var proton = Path.Join(Destination, "GE-Proton10-4", "proton");
        Assert.Equal("#!/bin/sh\n", File.ReadAllText(proton));
        Assert.Equal(executable, File.GetUnixFileMode(proton));
        Assert.Equal("lib", new DirectoryInfo(Path.Join(Destination, "GE-Proton10-4", "files", "lib64")).LinkTarget);
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("GE-Proton10-4/../../escape")]
    public void ExtractTarGz_FileOutsideTheFolder_IsRefused(string name)
    {
        using var archive = TarGz(Regular(name, "x"));

        Assert.Throws<InvalidDataException>(() => ProtonDownloadService.ExtractTarGz(archive, Destination, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(_dir.Join("escape")));
    }

    [Theory]
    [InlineData("/etc")]
    [InlineData("../../outside")]
    public void ExtractTarGz_LinkOutsideTheFolder_IsRefused(string target)
    {
        using var archive = TarGz(Link("GE-Proton10-4/evil", target));

        Assert.Throws<InvalidDataException>(() => ProtonDownloadService.ExtractTarGz(archive, Destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ExtractTarGz_WritingThroughALinkedFolder_IsRefused()
    {
        using var archive = TarGz(
            new PaxTarEntry(TarEntryType.Directory, "real/"),
            Link("linked", "real"),
            Regular("linked/file", "x")
        );

        Assert.Throws<InvalidDataException>(() => ProtonDownloadService.ExtractTarGz(archive, Destination, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Path.Join(Destination, "real", "file")));
    }

    [Fact]
    public void ExtractTarGz_RootedName_StaysInsideTheFolder()
    {
        using var archive = TarGz(Regular("/etc/escape", "x"));

        ProtonDownloadService.ExtractTarGz(archive, Destination, TestContext.Current.CancellationToken);

        Assert.True(File.Exists(Path.Join(Destination, "etc", "escape")));
    }

    [Fact]
    public void ExtractTarGz_LinkThatEscapesThroughAnotherLink_IsRefused()
    {
        // "t" reads as inside on its own, but "s" goes up first, so t lands above the folder.
        using var archive = TarGz(
            new PaxTarEntry(TarEntryType.Directory, "GE/d/"),
            new PaxTarEntry(TarEntryType.Directory, "GE/a/b/c/"),
            Link("GE/a/b/c/s", "../../../d"),
            Link("GE/a/b/c/t", "s/../../../ESCAPED")
        );

        Assert.Throws<InvalidDataException>(() => ProtonDownloadService.ExtractTarGz(archive, Destination, TestContext.Current.CancellationToken));
        Assert.False(Path.Exists(_dir.Join("ESCAPED")));
        Assert.False(Path.Exists(Path.Join(Destination, "GE", "a", "b", "c", "t")));
    }

    [Fact]
    public void ExtractTarGz_FileWrittenOverALinkChain_IsRefusedAndStaysInside()
    {
        using var archive = TarGz(
            new PaxTarEntry(TarEntryType.Directory, "GE/d/"),
            new PaxTarEntry(TarEntryType.Directory, "GE/a/b/c/"),
            Link("GE/a/b/c/s", "../../../d"),
            Link("GE/a/b/c/t", "s/../../../ESCAPED"),
            Regular("GE/a/b/c/t", "x")
        );

        Assert.Throws<InvalidDataException>(() => ProtonDownloadService.ExtractTarGz(archive, Destination, TestContext.Current.CancellationToken));
        Assert.False(Path.Exists(_dir.Join("ESCAPED")));
        Assert.Equal([Destination], Directory.GetFileSystemEntries(_dir.Path));
    }

    [Fact]
    public void ExtractTarGz_LinksThroughLinksThatStayInside_AreMade()
    {
        using var archive = TarGz(
            new PaxTarEntry(TarEntryType.Directory, "GE/files/lib/"),
            Regular("GE/files/lib/wine.so", "elf"),
            Link("GE/files/lib64", "lib"),
            Link("GE/files/bin/wine.so", "../lib64/wine.so")
        );

        ProtonDownloadService.ExtractTarGz(archive, Destination, TestContext.Current.CancellationToken);

        Assert.Equal("elf", File.ReadAllText(Path.Join(Destination, "GE", "files", "bin", "wine.so")));
    }

    [Fact]
    public void ExtractTarGz_LinkLoop_IsRefused()
    {
        using var archive = TarGz(Link("GE/a", "b"), Link("GE/b", "a/x"));

        Assert.Throws<InvalidDataException>(() => ProtonDownloadService.ExtractTarGz(archive, Destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ExtractTarGz_HardLinkToASymbolicLink_IsRefused()
    {
        using var archive = TarGz(
            Link("GE/s", ".."),
            new PaxTarEntry(TarEntryType.HardLink, "GE/h") { LinkName = "GE/s" }
        );

        Assert.Throws<InvalidDataException>(() => ProtonDownloadService.ExtractTarGz(archive, Destination, TestContext.Current.CancellationToken));
    }

    private static JsonElement Release(params string[] assets) =>
        JsonDocument
            .Parse(
                JsonSerializer.Serialize(
                    new
                    {
                        tag_name = "GE-Proton11-19",
                        assets = assets.Select(name => new
                        {
                            name,
                            browser_download_url = $"https://example.invalid/{name}",
                            size = name.Length,
                        }),
                    }
                )
            )
            .RootElement;

    [Theory]
    [InlineData(Architecture.X64, "GE-Proton11-19-x86_64")]
    [InlineData(Architecture.Arm64, "GE-Proton11-19-aarch64")]
    public void ParseRelease_PicksTheBuildForTheProcessor_WhateverTheOrder(Architecture cpu, string expected)
    {
        string[] assets =
        [
            "GE-Proton11-19-x86_64.tar.gz",
            "GE-Proton11-19-x86_64.sha512sum",
            "GE-Proton11-19-aarch64.sha512sum",
            "GE-Proton11-19-aarch64.tar.gz",
        ];

        foreach (var order in new[] { assets, assets.Reverse().ToArray() })
        {
            var release = ProtonDownloadService.ParseRelease(Release(order), cpu);

            Assert.Equal("GE-Proton11-19", release.Tag);
            Assert.Equal(expected, release.Name);
            Assert.EndsWith($"/{expected}.tar.gz", release.TarballUrl);
            Assert.EndsWith($"/{expected}.sha512sum", release.ChecksumUrl);
            Assert.Equal($"{expected}.tar.gz".Length, release.Size);
        }
    }

    [Fact]
    public void ParseRelease_OlderReleaseWithOneTarball_IsX86_64()
    {
        var release = ProtonDownloadService.ParseRelease(Release("GE-Proton10-4.sha512sum", "GE-Proton10-4.tar.gz"), Architecture.X64);

        Assert.Equal("GE-Proton10-4", release.Name);
        Assert.EndsWith("/GE-Proton10-4.sha512sum", release.ChecksumUrl);
    }

    [Fact]
    public void ParseRelease_NoBuildForTheProcessor_Throws()
    {
        Assert.Throws<InvalidDataException>(() =>
            ProtonDownloadService.ParseRelease(Release("GE-Proton10-4.sha512sum", "GE-Proton10-4.tar.gz"), Architecture.Arm64)
        );
    }

    [Fact]
    public void ParseRelease_ChecksumForAnotherBuildOnly_Throws()
    {
        Assert.Throws<InvalidDataException>(() =>
            ProtonDownloadService.ParseRelease(
                Release("GE-Proton11-19-x86_64.tar.gz", "GE-Proton11-19-aarch64.sha512sum", "GE-Proton11-19-aarch64.tar.gz"),
                Architecture.X64
            )
        );
    }

    private static GeProtonRelease Ge11 =>
        new("GE-Proton11-19", "GE-Proton11-19-x86_64", "https://example.invalid/ge.tar.gz", "https://example.invalid/ge.sha512sum", 10);

    private static string Vdf(string name) =>
        $$"""
        "compatibilitytools"
        {
          "compat_tools"
          {
            "{{name}}"
            {
              "install_path" "."
              "display_name" "{{name}}"
              "from_oslist" "windows"
              "to_oslist" "linux"
            }
          }
        }
        """;

    private void WriteTool(string folder, string internalName)
    {
        _dir.WriteFile($"steam/compatibilitytools.d/{folder}/proton", "#!/bin/sh\n");
        _dir.WriteFile($"steam/compatibilitytools.d/{folder}/compatibilitytool.vdf", Vdf(internalName));
    }

    [Theory]
    [InlineData("GE-Proton11-19-x86_64", "GE-Proton11-19-x86_64")]
    [InlineData("GE-Proton11-19", "GE-Proton11-19")]
    [InlineData("my-proton", "GE-Proton11-19-x86_64")]
    public void FindInstalled_FindsTheBuildByFolderOrInternalName(string folder, string internalName)
    {
        WriteTool("GE-Proton10-4", "GE-Proton10-4");
        WriteTool(folder, internalName);

        var found = ProtonDownloadService.FindInstalled(_dir.Join("steam", "compatibilitytools.d"), Ge11);

        Assert.NotNull(found);
        Assert.Equal(internalName, found.InternalName);
        Assert.Equal(folder, Path.GetFileName(found.Directory));
    }

    [Fact]
    public void FindInstalled_OtherBuildsOnly_IsNull()
    {
        WriteTool("GE-Proton10-4", "GE-Proton10-4");
        _dir.WriteFile("steam/compatibilitytools.d/GE-Proton11-19-x86_64/readme.txt", "no proton here");

        Assert.Null(ProtonDownloadService.FindInstalled(_dir.Join("steam", "compatibilitytools.d"), Ge11));
        Assert.Null(ProtonDownloadService.FindInstalled(_dir.Join("missing"), Ge11));
    }

    [Fact]
    public async Task InstallAsync_NamesTheBuildAsItsCompatibilityToolDoes()
    {
        using var archive = TarGz(
            new PaxTarEntry(TarEntryType.Directory, "GE-Proton11-19-x86_64/"),
            Regular("GE-Proton11-19-x86_64/proton", "#!/bin/sh\n"),
            Regular("GE-Proton11-19-x86_64/compatibilitytool.vdf", Vdf("GE-Proton11-19-x86_64"))
        );
        var bytes = archive.ToArray();
        var checksum = Convert.ToHexStringLower(SHA512.HashData(bytes)) + "  GE-Proton11-19-x86_64.tar.gz\n";
        var http = new Responder(url => url.EndsWith(".sha512sum") ? Encoding.UTF8.GetBytes(checksum) : bytes);
        var service = new ProtonDownloadService(http, new DiskInfoService(), new LogService(_dir.Join("gui.log")));

        var tool = await service.InstallAsync(Ge11, _dir.Join("steam"), null, TestContext.Current.CancellationToken);

        Assert.Equal("GE-Proton11-19-x86_64", tool.InternalName);
        Assert.Equal(_dir.Join("steam", "compatibilitytools.d", "GE-Proton11-19-x86_64"), tool.Directory);
        Assert.True(File.Exists(tool.ProtonBinary));
        Assert.Equal(["GE-Proton11-19-x86_64"], Directory.GetFileSystemEntries(_dir.Join("steam", "compatibilitytools.d")).Select(Path.GetFileName));

        // A second run finds it and downloads nothing.
        var requests = http.Requests;
        var again = await service.InstallAsync(Ge11, _dir.Join("steam"), null, TestContext.Current.CancellationToken);
        Assert.Equal(tool, again);
        Assert.Equal(requests, http.Requests);
    }

    /// <summary>Answers every request with the bytes <paramref name="body"/> gives for its URL.</summary>
    private sealed class Responder(Func<string, byte[]> body) : HttpMessageHandler, IHttpClientFactory
    {
        public int Requests { get; private set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body(request.RequestUri!.ToString())) }
            );
        }
    }

    [Fact]
    public void ParseChecksum_ReadsTheHexDigest()
    {
        var hex = new string('a', 64) + new string('F', 64);

        Assert.Equal(hex, ProtonDownloadService.ParseChecksum($"{hex}  GE-Proton10-4.tar.gz\n"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Not Found")]
    [InlineData("abc123  GE-Proton10-4.tar.gz")]
    public void ParseChecksum_Unreadable_Throws(string text)
    {
        Assert.Throws<InvalidDataException>(() => ProtonDownloadService.ParseChecksum(text));
    }
}
