using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Steam;

public sealed class DistroInfoTests
{
    [Theory]
    [InlineData("ID=steamos\nID_LIKE=arch", DistroFamily.SteamOS)]
    [InlineData("ID=bazzite\nID_LIKE=\"fedora\"", DistroFamily.Bazzite)]
    [InlineData("ID=cachyos\nID_LIKE=arch", DistroFamily.Arch)]
    [InlineData("ID=arch", DistroFamily.Arch)]
    [InlineData("ID=nobara\nID_LIKE=\"rhel centos fedora\"", DistroFamily.Fedora)]
    [InlineData("ID=linuxmint\nID_LIKE=\"ubuntu debian\"", DistroFamily.Debian)]
    [InlineData("ID=ubuntu\nID_LIKE=debian", DistroFamily.Debian)]
    [InlineData("ID=opensuse-tumbleweed\nID_LIKE=\"opensuse suse\"", DistroFamily.Other)]
    [InlineData("", DistroFamily.Other)]
    public void Family_FollowsIdThenIdLike(string osRelease, DistroFamily expected)
    {
        Assert.Equal(expected, DistroInfo.Parse(osRelease).Family);
    }

    [Fact]
    public void Parse_SkipsCommentsAndStripsQuotes()
    {
        var info = DistroInfo.Parse("# os-release\nNAME='Fedora Linux'\nID=Fedora\nPRETTY_NAME=\"Fedora Linux 41\"\n");

        Assert.Equal("fedora", info.Id);
        Assert.Equal("Fedora Linux", info.Name);
    }

    [Fact]
    public void SteamOs_PointsToDiscover()
    {
        var info = DistroInfo.Parse("ID=steamos\nID_LIKE=arch");

        Assert.Null(info.ProtontricksInstallCommand);
        Assert.Contains("Discover", info.ProtontricksInstallHint);
    }

    [Theory]
    [InlineData("ID=arch", "sudo pacman -S protontricks", "sudo pacman -S winetricks cabextract")]
    [InlineData("ID=fedora", "sudo dnf install protontricks", "sudo dnf install winetricks cabextract")]
    [InlineData("ID=debian", DistroInfo.FlatpakInstallCommand, "sudo apt install winetricks cabextract")]
    [InlineData("ID=gentoo", DistroInfo.FlatpakInstallCommand, DistroInfo.FlatpakInstallCommand)]
    public void InstallCommands_UseThePackageManager(string osRelease, string protontricks, string winetricks)
    {
        var info = DistroInfo.Parse(osRelease);

        Assert.Equal(protontricks, info.ProtontricksInstallCommand);
        Assert.Equal(winetricks, info.WinetricksInstallCommand);
        Assert.Contains("command below", info.ProtontricksInstallHint);
    }
}
