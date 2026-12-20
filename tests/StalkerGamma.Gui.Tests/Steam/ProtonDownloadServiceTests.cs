using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.Versioning;
using System.Text;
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
